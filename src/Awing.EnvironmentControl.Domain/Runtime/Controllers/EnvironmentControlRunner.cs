using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Execution;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 环控实时运行宿主。
/// 它把 <see cref="EnvironmentController"/> 和 <see cref="IControlCommandScheduler"/> 封装起来，
/// 对外提供更适合服务接入的“启动后持续运行”模型。
/// </summary>
public sealed class EnvironmentControlRunner : IEnvironmentControlRunner, IDisposable
{
    private readonly IEnvironmentController _controller;
    private readonly IControlCommandScheduler _scheduler;
    private readonly object _syncRoot = new();

    private CancellationTokenSource? _cancellation;
    private Thread? _tickThread;
    private Thread? _dispatchThread;
    private RunnerContext? _context;

    public EnvironmentControlRunner()
        : this(new EnvironmentController(), new ControlCommandScheduler())
    {
    }

    public EnvironmentControlRunner(
        IEnvironmentController controller,
        IControlCommandScheduler scheduler)
    {
        _controller = controller;
        _scheduler = scheduler;
    }

    public event Action<EnvironmentControlTickResult>? TickCompleted;

    public event Action<IReadOnlyList<ControlCommand>>? CommandsDispatched;

    public event Action<Exception>? Faulted;

    public bool IsRunning
    {
        get
        {
            lock (_syncRoot)
            {
                return _context is not null;
            }
        }
    }

    /// <summary>
    /// 启动 Runner 后，会创建两条后台线程：
    /// 1. Tick 线程：按固定周期重算控制结果；
    /// 2. Dispatch 线程：按更高频率检查是否有命令到点需要派发。
    /// </summary>
    public void Start(
        EnvironmentControlConfiguration configuration,
        IEnvironmentControlInputSource inputSource,
        EnvironmentControlRunnerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(inputSource);

        options ??= new EnvironmentControlRunnerOptions();

        lock (_syncRoot)
        {
            if (_context is not null)
            {
                throw new InvalidOperationException("EnvironmentControlRunner is already running.");
            }

            _cancellation = new CancellationTokenSource();
            _context = new RunnerContext(configuration, inputSource, options);
            _tickThread = new Thread(RunTickLoop)
            {
                IsBackground = true,
                Name = "EnvironmentControlRunner-Tick"
            };
            _dispatchThread = new Thread(RunDispatchLoop)
            {
                IsBackground = true,
                Name = "EnvironmentControlRunner-Dispatch"
            };

            _tickThread.Start();
            _dispatchThread.Start();
        }
    }

    /// <summary>
    /// 停止后台线程并释放本次运行上下文。
    /// 如果 Stop 由后台线程自身调用，则不会尝试 Join 自己，避免死锁。
    /// </summary>
    public void Stop()
    {
        Thread? tickThread;
        Thread? dispatchThread;
        CancellationTokenSource? cancellation;

        lock (_syncRoot)
        {
            tickThread = _tickThread;
            dispatchThread = _dispatchThread;
            cancellation = _cancellation;
            _tickThread = null;
            _dispatchThread = null;
            _cancellation = null;
            _context = null;
        }

        cancellation?.Cancel();

        if (tickThread is not null && tickThread.IsAlive && !ReferenceEquals(Thread.CurrentThread, tickThread))
        {
            tickThread.Join();
        }

        if (dispatchThread is not null && dispatchThread.IsAlive && !ReferenceEquals(Thread.CurrentThread, dispatchThread))
        {
            dispatchThread.Join();
        }

        cancellation?.Dispose();
    }

    public void Dispose() => Stop();

    /// <summary>
    /// Tick 线程主循环。
    /// 每一拍都执行：
    /// 输入采集 -> 调用控制器 Tick -> 更新已发布命令时间线 -> 触发 TickCompleted。
    /// </summary>
    private void RunTickLoop()
    {
        try
        {
            while (TryGetSnapshot(out var snapshot))
            {
                if (snapshot.CancellationToken.IsCancellationRequested)
                {
                    return;
                }

                var now = DateTimeOffset.Now;
                if (now < snapshot.NextTickAt)
                {
                    Thread.Sleep(TimeSpan.FromMilliseconds(50));
                    continue;
                }

                var input = snapshot.InputSource.CreateInputFrame(now);
                var tick = _controller.Tick(
                    snapshot.Configuration,
                    input,
                    snapshot.ControllerState,
                    snapshot.Options.ToPlannerOptions());
                var scheduleState = snapshot.ScheduleState.Commands.Count == 0
                    ? _scheduler.Initialize(tick.PlannedCycles, now)
                    : _scheduler.UpdatePlan(snapshot.ScheduleState, tick.PlannedCycles, now).NextState;

                lock (_syncRoot)
                {
                    if (_context is null)
                    {
                        return;
                    }

                    _context.ControllerState = tick.StateAfter;
                    _context.ScheduleState = scheduleState;
                    _context.NextTickAt = snapshot.NextTickAt.Add(snapshot.Options.TickInterval);
                }

                TickCompleted?.Invoke(tick);
            }
        }
        catch (Exception ex)
        {
            Faulted?.Invoke(ex);
            Stop();
        }
    }

    /// <summary>
    /// Dispatch 线程主循环。
    /// 它不再重算计划，只按真实时钟推进调度器，并把到点命令通过事件抛给调用方。
    /// </summary>
    private void RunDispatchLoop()
    {
        try
        {
            while (TryGetSnapshot(out var snapshot))
            {
                if (snapshot.CancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (snapshot.ScheduleState.Commands.Count > 0)
                {
                    var now = DateTimeOffset.Now;
                    var dispatch = _scheduler.AdvanceTo(snapshot.ScheduleState, now);
                    if (dispatch.NextState.NextCommandIndex != snapshot.ScheduleState.NextCommandIndex)
                    {
                        lock (_syncRoot)
                        {
                            if (_context is null)
                            {
                                return;
                            }

                            _context.ScheduleState = dispatch.NextState;
                        }
                    }

                    if (dispatch.DueCommands.Count > 0)
                    {
                        CommandsDispatched?.Invoke(dispatch.DueCommands);
                    }
                }

                Thread.Sleep(snapshot.Options.DispatchInterval);
            }
        }
        catch (Exception ex)
        {
            Faulted?.Invoke(ex);
            Stop();
        }
    }

    /// <summary>
    /// 读取一份当前运行快照。
    /// 这里会复制运行所需状态，避免后台线程长时间持有锁执行重逻辑。
    /// </summary>
    private bool TryGetSnapshot(out RunnerSnapshot snapshot)
    {
        lock (_syncRoot)
        {
            if (_context is null || _cancellation is null)
            {
                snapshot = default;
                return false;
            }

            snapshot = new RunnerSnapshot(
                _context.Configuration,
                _context.InputSource,
                _context.Options,
                _context.ControllerState,
                _context.ScheduleState,
                _context.NextTickAt,
                _cancellation.Token);
            return true;
        }
    }

    /// <summary>
    /// Runner 的内部可变上下文。
    /// 它只在锁保护下读写，对外线程永远通过快照访问。
    /// </summary>
    private sealed class RunnerContext(
        EnvironmentControlConfiguration configuration,
        IEnvironmentControlInputSource inputSource,
        EnvironmentControlRunnerOptions options)
    {
        public EnvironmentControlConfiguration Configuration { get; } = configuration;

        public IEnvironmentControlInputSource InputSource { get; } = inputSource;

        public EnvironmentControlRunnerOptions Options { get; } = options;

        public EnvironmentControlState ControllerState { get; set; } = EnvironmentControlState.Empty;

        public ControlCommandScheduleState ScheduleState { get; set; } = ControlCommandScheduleState.Empty;

        public DateTimeOffset NextTickAt { get; set; } = DateTimeOffset.Now;
    }

    private readonly record struct RunnerSnapshot(
        EnvironmentControlConfiguration Configuration,
        IEnvironmentControlInputSource InputSource,
        EnvironmentControlRunnerOptions Options,
        EnvironmentControlState ControllerState,
        ControlCommandScheduleState ScheduleState,
        DateTimeOffset NextTickAt,
        CancellationToken CancellationToken);
}
