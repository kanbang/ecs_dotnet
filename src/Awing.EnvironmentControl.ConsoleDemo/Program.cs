using System.Text;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Controllers;
using Awing.EnvironmentControl.Domain.Runtime.Execution;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Infrastructure;
using Awing.EnvironmentControl.Simulation.Models;

namespace Awing.EnvironmentControl.ConsoleDemo;

internal static class Program
{
    private static readonly object ConsoleLock = new();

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
        var runtime = new DemoRuntimeState();
        var controller = new EnvironmentController();
        var scheduler = new ControlCommandScheduler();
        var startTime = DateTimeOffset.Now;
        var runDuration = TimeSpan.FromMinutes(2);
        var tickInterval = TimeSpan.FromSeconds(5);
        var dispatchInterval = TimeSpan.FromMilliseconds(100);
        var endTime = startTime.Add(runDuration);
        var inputSource = new ScenarioEnvironmentInputSource(
            CreateBaseScenario(configuration),
            startTime,
            new EnvironmentSimulationSignalProfile
            {
                OutdoorTemperatureRatePerMinute = 0.8,
                IndoorTemperatureRatePerMinute = 1.4,
                HumidityRatePerMinute = 0.9,
                CO2RatePerMinute = 120,
                NH3RatePerMinute = 2.5,
                WindSpeedRatePerMinute = 0.6,
                PressureRatePerMinute = 1.2,
                StepAfterSeconds = 35,
                IndoorTemperatureStepDelta = 1.8,
                CO2StepDelta = 280,
                WindSpeedStepDelta = 0.8
            });

        using var cancellation = new CancellationTokenSource(runDuration);
        Console.CancelKeyPress += OnCancelKeyPress;

        try
        {
            WriteLine("Realtime demo started.");
            WriteLine("Tick thread: every 5s");
            WriteLine("Dispatch thread: every 100ms");
            WriteLine("Press Ctrl+C to stop earlier.");
            WriteLine(string.Empty);

            var tickThread = new Thread(() => RunTickLoop(configuration, controller, scheduler, inputSource, runtime, tickInterval, endTime, cancellation.Token))
            {
                IsBackground = true,
                Name = "EnvControl-Tick"
            };
            var dispatchThread = new Thread(() => RunDispatchLoop(scheduler, runtime, dispatchInterval, endTime, cancellation.Token))
            {
                IsBackground = true,
                Name = "EnvControl-Dispatch"
            };

            tickThread.Start();
            dispatchThread.Start();
            tickThread.Join();
            cancellation.Cancel();
            dispatchThread.Join();

            WriteLine(string.Empty);
            WriteLine("Realtime demo finished.");
        }
        finally
        {
            Console.CancelKeyPress -= OnCancelKeyPress;
        }

        void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs eventArgs)
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        }
    }

    private static void RunTickLoop(
        EnvironmentControlConfiguration configuration,
        EnvironmentController controller,
        ControlCommandScheduler scheduler,
        ScenarioEnvironmentInputSource inputSource,
        DemoRuntimeState runtime,
        TimeSpan tickInterval,
        DateTimeOffset endTime,
        CancellationToken cancellationToken)
    {
        var nextSampleAt = DateTimeOffset.Now;

        while (!cancellationToken.IsCancellationRequested && DateTimeOffset.Now < endTime)
        {
            var now = DateTimeOffset.Now;
            if (now < nextSampleAt)
            {
                Thread.Sleep(TimeSpan.FromMilliseconds(50));
                continue;
            }

            var input = inputSource.CreateInputFrame(now);
            EnvironmentControlState currentState;
            ControlCommandScheduleState currentScheduleState;

            lock (runtime.SyncRoot)
            {
                currentState = runtime.ControllerState;
                currentScheduleState = runtime.ScheduleState;
            }

            var tick = controller.Tick(configuration, input, currentState);
            var nextScheduleState = currentScheduleState.Commands.Count == 0
                ? scheduler.Initialize(tick.PlannedCycles, now)
                : scheduler.UpdatePlan(currentScheduleState, tick.PlannedCycles, now).NextState;

            lock (runtime.SyncRoot)
            {
                runtime.ControllerState = tick.StateAfter;
                runtime.ScheduleState = nextScheduleState;
            }

            PrintRealtimeSnapshot(tick, input);
            nextSampleAt = nextSampleAt.Add(tickInterval);
        }
    }

    private static void RunDispatchLoop(
        ControlCommandScheduler scheduler,
        DemoRuntimeState runtime,
        TimeSpan dispatchInterval,
        DateTimeOffset endTime,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && DateTimeOffset.Now < endTime)
        {
            var now = DateTimeOffset.Now;
            ControlCommandScheduleState scheduleState;

            lock (runtime.SyncRoot)
            {
                scheduleState = runtime.ScheduleState;
            }

            if (scheduleState.Commands.Count > 0)
            {
                var dispatch = scheduler.AdvanceTo(scheduleState, now);
                if (dispatch.NextState.NextCommandIndex != scheduleState.NextCommandIndex)
                {
                    lock (runtime.SyncRoot)
                    {
                        runtime.ScheduleState = dispatch.NextState;
                    }
                }

                if (dispatch.DueCommands.Count > 0)
                {
                    PrintDispatchedCommands(now, dispatch.DueCommands);
                }
            }

            Thread.Sleep(dispatchInterval);
        }
    }

    private static EnvironmentControlScenario CreateBaseScenario(
        EnvironmentControlConfiguration configuration,
        int? dayAge = null,
        int? quantity = null) =>
        new()
        {
            OverrideDayAge = dayAge ?? configuration.Breeding.DayAge,
            OverrideCurrentQuantity = quantity ?? configuration.Breeding.CurrentQuantity,
            IndoorAverageTemperature = 24.5,
            OutdoorTemperature = 17.5,
            IndoorHumidity = 68,
            WindSpeed = 0.6,
            CO2 = 850,
            NH3 = 8,
            Pressure = 20,
            IsDaytime = true,
            HeatingActive = false,
            AllowDehumidification = true,
            AllowLongitudinalVentilation = true,
            WetCurtainActive = false
        };

    private static void PrintRealtimeSnapshot(EnvironmentControlTickResult tick, EnvironmentControlInputFrame input)
    {
        WriteLine($"[{tick.Timestamp:HH:mm:ss}] Tick");
        WriteLine($"  Input: indoor={FormatNumber(input.IndoorAvgTemp)}C, outdoor={FormatNumber(input.OutdoorTemp)}C, humidity={FormatNumber(input.Humidity)}%, wind={FormatNumber(input.WindSpeed)}, CO2={input.CO2?.ToString() ?? "-"}, NH3={input.NH3?.ToString() ?? "-"}, pressure={FormatNumber(input.Pressure)}Pa");
        WriteLine($"  DesiredMode: {tick.DesiredMode}");
        WriteLine($"  FinalMode: {tick.Mode}");
        WriteLine($"  Level: {tick.Level ?? "-"}");
        WriteLine($"  RequestedLevel: {tick.RequestedLevel ?? "-"}");
        WriteLine($"  Phase: {tick.ExecutionPhase}");
        WriteLine($"  DemandAirVolume: {FormatNumber(tick.DemandAirVolume)} m3/h");
        WriteLine($"  PlannedAirVolume: {FormatNumber(tick.PlannedAirVolume)} m3/h");
        WriteLine($"  Rules: {(tick.TriggeredRules.Count == 0 ? "-" : string.Join(", ", tick.TriggeredRules))}");
        WriteLine($"  Reason: {tick.Reason ?? "-"}");

        if (tick.CurrentCycle is not null)
        {
            WriteLine($"  CurrentCycle: #{tick.CurrentCycle.CycleSequence} {tick.CurrentCycle.StartTime:HH:mm:ss} - {tick.CurrentCycle.EndTime:HH:mm:ss}");
            WriteLine($"    FanOpenDuration: {tick.CurrentCycle.FanOpenDurationSeconds}s, VariableFrequency: {tick.CurrentCycle.VariableFanFrequency}Hz, AlternateRunCount: {tick.CurrentCycle.AlternateRunCount}");
        }

        WriteLine(string.Empty);
    }

    private static void PrintDispatchedCommands(DateTimeOffset now, IReadOnlyList<ControlCommand> commands)
    {
        WriteLine($"[{now:HH:mm:ss.fff}] Dispatch {commands.Count} command(s)");
        foreach (var command in commands)
        {
            var suffix = string.IsNullOrWhiteSpace(command.Unit)
                ? string.Empty
                : $" {command.Unit}";
            WriteLine($"  -> {command.Timestamp:HH:mm:ss} {command.EquipmentType}/{command.EquipmentId} {command.CommandType} {FormatNumber(command.Value)}{suffix}");
        }

        WriteLine(string.Empty);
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
}

internal sealed class DemoRuntimeState
{
    public object SyncRoot { get; } = new();

    public EnvironmentControlState ControllerState { get; set; } = EnvironmentControlState.Empty;

    public ControlCommandScheduleState ScheduleState { get; set; } = ControlCommandScheduleState.Empty;
}
