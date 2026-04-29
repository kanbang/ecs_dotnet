using System.Text;
using System.Collections.Concurrent;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Controllers;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Infrastructure;

namespace Awing.EnvironmentControl.ConsoleDemo;

/// <summary>
/// 面向真实服务接入方式的最小控制台示例。
/// 推荐把这个文件当成“如何使用 EnvironmentControlRunner”的参考入口：
/// 1. 加载配置；
/// 2. 提供输入源；
/// 3. 启动 Runner；
/// 4. 订阅 Tick 和命令派发事件；
/// 5. 在事件中做轻量处理，把重操作移出 Runner 线程。
/// </summary>
internal static class Program
{
    private static readonly object ConsoleLock = new();
    // 事件线程只负责把日志文本快速入队，避免慢控制台输出阻塞 Tick/Dispatch 线程。
    private static readonly BlockingCollection<string> LogQueue = [];

    public static int Main(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        try
        {
            var databasePath = ResolveDatabasePath(args);
            var repository = new EnvironmentControlConfigurationRepository();
            var configuration = repository.Load(databasePath);

            WriteLine("Awing Environment Control Console Demo");
            WriteLine($"Database: {databasePath}");
            WriteLine($"Default DayAge: {configuration.Breeding.DayAge}, Quantity: {configuration.Breeding.CurrentQuantity}");
            WriteLine(string.Empty);

            RunRealtimeDemo(configuration);
            return 0;
        }
        catch (Exception ex)
        {
            WriteError("Console demo failed.");
            WriteError(ex.ToString());
            return 1;
        }
    }

    private static void RunRealtimeDemo(EnvironmentControlConfiguration configuration)
    {
        using var runner = new EnvironmentControlRunner();
        using var logCompleted = new ManualResetEventSlim(false);
        // 输入源负责根据真实时钟持续生成一帧帧环境输入。
        // 真实服务里可以替换成 PLC/采集服务/消息总线提供的输入源实现。
        var inputSource = new ConsoleEnvironmentInputSource(configuration, DateTimeOffset.Now);
        // 参考接入点：
        // 真实项目里通常在这里接入“采集适配器”，由它把 PLC/传感器/上位服务数据
        // 映射成 Domain 统一输入模型 EnvironmentControlInput。
        var completed = new ManualResetEventSlim(false);
        var faulted = false;
        // 单独的日志线程负责真正写控制台，避免控制台 I/O 反向拖慢控制线程。
        var logThread = new Thread(() => RunLogLoop(logCompleted))
        {
            IsBackground = true,
            Name = "ConsoleDemo-Log"
        };

        // 事件回调里只做“轻量入队”，不要直接做阻塞 I/O、数据库写入或网络调用。
        // 参考用法：
        // TickCompleted / CommandsDispatched 适合做日志、监控、转发；
        // 如果要写库、调接口或推消息，建议在这里快速入队，交给别的线程慢慢处理。
        runner.TickCompleted += tick => EnqueueRealtimeSnapshot(tick);
        runner.CommandsDispatched += commands => EnqueueDispatchedCommands(DateTimeOffset.Now, commands);
        runner.Faulted += ex =>
        {
            faulted = true;
            EnqueueError("Runner faulted.");
            EnqueueError(ex.ToString());
            completed.Set();
        };

        Console.CancelKeyPress += OnCancelKeyPress;

        try
        {
            logThread.Start();
            EnqueueLine("Realtime demo started.");
            EnqueueLine("Runner internally uses 2 threads:");
            EnqueueLine("  Tick loop: every 5s");
            EnqueueLine("  Dispatch loop: every 100ms");
            EnqueueLine("Press Ctrl+C to stop earlier.");
            EnqueueLine(string.Empty);

            runner.Start(
                configuration,
                inputSource,
                new EnvironmentControlRunnerOptions
                {
                    // Demo 采用“低频规划 + 高频派发”的典型节奏：
                    // 每 5 秒重算一次控制结果，每 100ms 检查一次是否有到点命令需要派发。
                    // 参考调参：
                    // TickInterval 控制“多久重算一次决策”，DispatchInterval 控制“多久扫一次待下发命令”。
                    TickInterval = TimeSpan.FromSeconds(5),
                    DispatchInterval = TimeSpan.FromMilliseconds(100),
                    PlanningCycleCount = 6,
                    FreezeLeadTime = TimeSpan.FromSeconds(15),
                    AirInletLeadTime = TimeSpan.FromSeconds(5)
                });

            completed.Wait(TimeSpan.FromMinutes(2));
        }
        finally
        {
            runner.Stop();
            Console.CancelKeyPress -= OnCancelKeyPress;
            LogQueue.CompleteAdding();
            logThread.Join();
            logCompleted.Dispose();
        }

        if (!faulted)
        {
            WriteLine(string.Empty);
            WriteLine("Realtime demo finished.");
        }

        void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs eventArgs)
        {
            eventArgs.Cancel = true;
            completed.Set();
        }
    }

    /// <summary>
    /// 把 Tick 结果格式化成多行文本并入队。
    /// 注意这里故意不直接写控制台，避免阻塞 Runner 的 Tick 线程。
    /// </summary>
    private static void EnqueueRealtimeSnapshot(EnvironmentControlTickResult tick)
    {
        var input = tick.InputFrame;

        EnqueueLine($"[{tick.Timestamp:HH:mm:ss}] Tick");
        EnqueueLine($"  Input: indoor={FormatNumber(input.IndoorAvgTemp)}C, outdoor={FormatNumber(input.OutdoorTemp)}C, humidity={FormatNumber(input.Humidity)}%, wind={FormatNumber(input.WindSpeed)}, CO2={input.CO2?.ToString() ?? "-"}, NH3={input.NH3?.ToString() ?? "-"}, pressure={FormatNumber(input.Pressure)}Pa");
        EnqueueLine($"  DesiredMode: {tick.DesiredMode}");
        EnqueueLine($"  FinalMode: {tick.Mode}");
        EnqueueLine($"  Level: {tick.Level ?? "-"}");
        EnqueueLine($"  RequestedLevel: {tick.RequestedLevel ?? "-"}");
        EnqueueLine($"  Phase: {tick.ExecutionPhase}");
        EnqueueLine($"  RawDemandAirVolume: {FormatNumber(tick.RawDemandAirVolume)} m3/h");
        EnqueueLine($"  ConstrainedDemandAirVolume: {FormatNumber(tick.ConstrainedDemandAirVolume)} m3/h");
        EnqueueLine($"  SelectedDemandAirVolume: {FormatNumber(tick.SelectedDemandAirVolume)} m3/h");
        EnqueueLine($"  ExecutedAirVolume: {FormatNumber(tick.ExecutedAirVolume)} m3/h");
        EnqueueLine($"  PlannedAirVolume: {FormatNumber(tick.PlannedAirVolume)} m3/h");
        EnqueueLine($"  Rules: {(tick.TriggeredRules.Count == 0 ? "-" : string.Join(", ", tick.TriggeredRules))}");
        EnqueueLine($"  Reason: {tick.Reason ?? "-"}");

        if (tick.CurrentCycle is not null)
        {
            EnqueueLine($"  CurrentCycle: #{tick.CurrentCycle.CycleSequence} {tick.CurrentCycle.StartTime:HH:mm:ss} - {tick.CurrentCycle.EndTime:HH:mm:ss}");
            EnqueueLine($"    FanOpenDuration: {tick.CurrentCycle.FanOpenDurationSeconds}s, VariableFrequency: {tick.CurrentCycle.VariableFanFrequency}Hz, AlternateRunCount: {tick.CurrentCycle.AlternateRunCount}");
        }

        EnqueueLine(string.Empty);
    }

    /// <summary>
    /// 把到期命令格式化成多行文本并入队。
    /// 注意这里故意不直接写控制台，避免阻塞 Runner 的命令派发线程。
    /// </summary>
    private static void EnqueueDispatchedCommands(DateTimeOffset now, IReadOnlyList<ControlCommand> commands)
    {
        EnqueueLine($"[{now:HH:mm:ss.fff}] Dispatch {commands.Count} command(s)");
        foreach (var command in commands)
        {
            var suffix = string.IsNullOrWhiteSpace(command.Unit)
                ? string.Empty
                : $" {command.Unit}";
            EnqueueLine($"  -> {command.Timestamp:HH:mm:ss} {command.EquipmentType}/{command.EquipmentId} {command.CommandType} {FormatNumber(command.Value)}{suffix}");
        }

        EnqueueLine(string.Empty);
    }

    private static string ResolveDatabasePath(string[] args)
    {
        if (args.Length > 0 && File.Exists(args[0]))
        {
            return Path.GetFullPath(args[0]);
        }

        var workspaceRoot = FindWorkspaceRoot();
        var defaultPath = Path.Combine(workspaceRoot, "AwingIoT.db");
        if (!File.Exists(defaultPath))
        {
            throw new FileNotFoundException("Could not find AwingIoT.db. Pass the database path as the first argument.", defaultPath);
        }

        return defaultPath;
    }

    private static string FindWorkspaceRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "src")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        return Directory.GetCurrentDirectory();
    }

    private static string FormatNumber(double? value) =>
        value?.ToString("0.###") ?? "-";

    /// <summary>
    /// 日志线程主循环。
    /// 所有真正的控制台输出都集中在这里完成，保证输出顺序稳定，也避免影响业务线程时序。
    /// </summary>
    private static void RunLogLoop(ManualResetEventSlim completed)
    {
        try
        {
            foreach (var message in LogQueue.GetConsumingEnumerable())
            {
                if (message.StartsWith("[ERR] ", StringComparison.Ordinal))
                {
                    WriteError(message[6..]);
                    continue;
                }

                WriteLine(message);
            }
        }
        finally
        {
            completed.Set();
        }
    }

    /// <summary>
    /// 普通日志入队。
    /// 如果队列已经关闭，则静默丢弃，避免关闭阶段再抛出异常。
    /// </summary>
    private static void EnqueueLine(string message)
    {
        if (!LogQueue.IsAddingCompleted)
        {
            LogQueue.Add(message);
        }
    }

    /// <summary>
    /// 错误日志入队。
    /// 通过特殊前缀让日志线程统一转发到 stderr。
    /// </summary>
    private static void EnqueueError(string message)
    {
        if (!LogQueue.IsAddingCompleted)
        {
            LogQueue.Add($"[ERR] {message}");
        }
    }

    private static void WriteLine(string message)
    {
        lock (ConsoleLock)
        {
            Console.WriteLine(message);
        }
    }

    private static void WriteError(string message)
    {
        lock (ConsoleLock)
        {
            Console.Error.WriteLine(message);
        }
    }

    private sealed class ConsoleEnvironmentInputSource : IEnvironmentControlInputSource
    {
        private readonly EnvironmentControlInput _baselineInput;
        private readonly DateTimeOffset _startedAt;

        public ConsoleEnvironmentInputSource(
            EnvironmentControlConfiguration configuration,
            DateTimeOffset startedAt)
        {
            _startedAt = startedAt;
            // 基线值相当于“现场默认工况”。
            // 真实项目里这里通常来自配置、设备台账或最近一次可靠采样，而不是硬编码。
            _baselineInput = new EnvironmentControlInput
            {
                Timestamp = startedAt,
                BatchStartTime = startedAt.AddDays(-(configuration.Breeding.DayAge - 1)),
                DayAge = configuration.Breeding.DayAge,
                CurrentQuantity = configuration.Breeding.CurrentQuantity,
                IndoorAvgTemp = 24.5,
                OutdoorTemp = 17.5,
                Humidity = 68,
                WindSpeed = 0.6,
                CO2 = 850,
                NH3 = 8,
                Pressure = 20,
                IsDaytime = true,
                HeatingActive = false,
                AllowDehumidification = true,
                AllowLongitudinalVentilation = true,
                WetCurtainActive = false,
                IndoorTemperatureSensorAvailable = true,
                OutdoorTemperatureSensorAvailable = true,
                HumiditySensorAvailable = true,
                CO2SensorAvailable = true,
                NH3SensorAvailable = true,
                PressureSensorAvailable = true
            };
        }

        public EnvironmentControlInput CreateInputFrame(DateTimeOffset now)
        {
            // 参考替换点：
            // 这里是把外部世界翻译成 EnvironmentControlInput 的唯一地方。
            // 如果接 PLC/采集服务，通常直接在这里读取并映射字段；
            // 如果接消息总线，也可以改成返回最近一次缓存快照。
            var elapsedMinutes = Math.Max(0, (now - _startedAt).TotalMinutes);
            var hour = now.Hour + (now.Minute / 60.0);
            var daytimeWave = Math.Sin(((hour - 6) / 24.0) * (Math.PI * 2));
            var shortCycleWave = Math.Sin(elapsedMinutes / 6.0);
            var stressPulse = elapsedMinutes >= 1.5 ? 1.0 : 0.0;

            var outdoorTemp = 18.5 + (daytimeWave * 4.5) + (shortCycleWave * 0.6);
            var indoorTemp = 24.8 + (daytimeWave * 2.2) + (shortCycleWave * 0.9) + (stressPulse * 1.2);
            var humidity = 67 - (daytimeWave * 5.5) + (Math.Cos(elapsedMinutes / 5.0) * 2.0);
            var co2 = 820 + (int)Math.Round((1 - daytimeWave) * 120 + stressPulse * 160 + Math.Max(0, shortCycleWave) * 80, MidpointRounding.AwayFromZero);
            var nh3 = 6 + (int)Math.Round(Math.Max(0, elapsedMinutes / 3.0), MidpointRounding.AwayFromZero);
            var pressure = 18 + (shortCycleWave * 3.5);
            var windSpeed = 0.8 + (Math.Max(0, daytimeWave) * 1.2);

            return new EnvironmentControlInput
            {
                // 下面这些字段就是现场接入时最值得对照的映射清单：
                // 时间、日龄、存栏、环境测点、允许条件、传感器可用性。
                Timestamp = now,
                BatchStartTime = _baselineInput.BatchStartTime,
                DayAge = _baselineInput.DayAge,
                CurrentQuantity = _baselineInput.CurrentQuantity,
                IndoorAvgTemp = Math.Round(indoorTemp, 1),
                OutdoorTemp = Math.Round(outdoorTemp, 1),
                Humidity = Math.Round(Math.Clamp(humidity, 45, 85), 1),
                CO2 = Math.Max(300, co2),
                NH3 = Math.Max(0, nh3),
                WindSpeed = Math.Round(windSpeed, 1),
                Pressure = Math.Round(pressure, 1),
                IsDaytime = hour >= 6 && hour < 18,
                HeatingActive = indoorTemp < 20,
                AllowDehumidification = true,
                AllowLongitudinalVentilation = true,
                WetCurtainActive = indoorTemp >= 29,
                IndoorTemperatureSensorAvailable = _baselineInput.IndoorTemperatureSensorAvailable,
                OutdoorTemperatureSensorAvailable = _baselineInput.OutdoorTemperatureSensorAvailable,
                HumiditySensorAvailable = _baselineInput.HumiditySensorAvailable,
                CO2SensorAvailable = _baselineInput.CO2SensorAvailable,
                NH3SensorAvailable = _baselineInput.NH3SensorAvailable,
                PressureSensorAvailable = _baselineInput.PressureSensorAvailable
            };
        }
    }
}
