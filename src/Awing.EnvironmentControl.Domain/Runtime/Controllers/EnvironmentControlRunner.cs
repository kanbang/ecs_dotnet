using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Execution;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 环控实时运行宿主。
/// 它把统一控制服务和命令调度器封装起来，对外提供“启动后持续运行”的模型。
/// </summary>
public sealed class EnvironmentControlRunner : IEnvironmentControlRunner, IDisposable
{
    private readonly IEnvironmentControlService _service;
    private readonly IControlCommandScheduler _scheduler;
    private readonly object _syncRoot = new();

    private CancellationTokenSource? _cancellation;
    private Thread? _tickThread;
    private Thread? _dispatchThread;
    private RunnerContext? _context;

    public EnvironmentControlRunner()
        : this(new EnvironmentControlService(), new ControlCommandScheduler())
    {
    }

    public EnvironmentControlRunner(
        IEnvironmentControlService service,
        IControlCommandScheduler scheduler)
    {
        _service = service;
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
    /// 启动后会创建两条后台线程：
    /// 1. Tick 线程按固定周期重算控制结果。
    /// 2. Dispatch 线程按更高频率检查并派发到点命令。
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
    /// 如果 Stop 由后台线程自身调用，则不会 Join 自己，避免死锁。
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
    /// 每一拍执行：输入采集 -> 统一控制服务 Tick -> 发布新的计划快照 -> 触发 TickCompleted。
    /// 它不直接改写调度器游标，避免与 Dispatch 线程并发覆盖调度状态。
    /// </summary>
    private void RunTickLoop()
    {
        try
        {
            while (TryGetTickSnapshot(out var snapshot))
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
                var tick = _service.Tick(
                    snapshot.Configuration,
                    input,
                    snapshot.ControllerState,
                    snapshot.ExecutionSnapshot,
                    snapshot.Options.ToPlannerOptions());

                lock (_syncRoot)
                {
                    if (_context is null)
                    {
                        return;
                    }

                    _context.ControllerState = tick.StateAfter;
                    _context.PendingPublishedCycles = tick.PlannedCycles;
                    _context.PendingPlanRevision = tick.StateAfter.CurrentPlanRevision;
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
    /// 它独占控制命令调度状态：
    /// 1. 吸收 Tick 线程发布的新计划
    /// 2. 基于最新已应用计划推进显式命令状态
    /// 执行线程是唯一消费者：它把命令从 Planned 推进到 Dispatched，
    /// 不再依赖数组游标表达消费进度。
    /// </summary>
    private void RunDispatchLoop()
    {
        try
        {
            while (TryGetDispatchSnapshot(out var snapshot))
            {
                if (snapshot.CancellationToken.IsCancellationRequested)
                {
                    return;
                }

                var scheduleState = snapshot.ScheduleState;
                if (snapshot.PendingPlanRevision > snapshot.AppliedPlanRevision)
                {
                    var rebuildAt = DateTimeOffset.Now;
                    var update = _scheduler.UpdatePlan(
                        scheduleState,
                        snapshot.PendingPublishedCycles,
                        rebuildAt,
                        CommandCatchUpMode.DispatchDueCommands);
                    scheduleState = update.NextState;

                    lock (_syncRoot)
                    {
                        if (_context is null)
                        {
                            return;
                        }

                        if (_context.AppliedPlanRevision == snapshot.AppliedPlanRevision
                            && _context.PendingPlanRevision == snapshot.PendingPlanRevision)
                        {
                            _context.ScheduleState = scheduleState;
                            _context.AppliedPlanRevision = snapshot.PendingPlanRevision;
                        }
                        else
                        {
                            continue;
                        }
                    }

                    if (update.DueCommands.Count > 0)
                    {
                        CommandsDispatched?.Invoke(update.DueCommands);
                    }
                }

                if (scheduleState.Commands.Count > 0)
                {
                    var now = DateTimeOffset.Now;
                    var dispatch = _scheduler.AdvanceTo(scheduleState, now);
                    if (!string.Equals(dispatch.NextState.PlanFingerprint, scheduleState.PlanFingerprint, StringComparison.Ordinal)
                        || dispatch.DueCommands.Count > 0)
                    {
                        lock (_syncRoot)
                        {
                            if (_context is null)
                            {
                                return;
                            }

                            _context.ScheduleState = dispatch.NextState;
                        }

                        scheduleState = dispatch.NextState;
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
    /// 读取 Tick 线程需要的运行快照。
    /// Tick 快照只包含控制计算真正需要的状态，不包含调度器游标，
    /// 从而避免 Tick 线程基于旧游标重新覆盖 Dispatch 线程的推进结果。
    /// </summary>
    private bool TryGetTickSnapshot(out TickSnapshot snapshot)
    {
        lock (_syncRoot)
        {
            if (_context is null || _cancellation is null)
            {
                snapshot = default;
                return false;
            }

            snapshot = new TickSnapshot(
                _context.Configuration,
                _context.InputSource,
                _context.Options,
                _context.ControllerState,
                new ControlCommandExecutionSnapshot
                {
                    Commands = _context.ScheduleState.Commands
                },
                _context.NextTickAt,
                _cancellation.Token);
            return true;
        }
    }

    /// <summary>
    /// 读取 Dispatch 线程需要的运行快照。
    /// Dispatch 线程是调度状态的唯一写入者；Tick 线程只能发布 pending plan。
    /// </summary>
    private bool TryGetDispatchSnapshot(out DispatchSnapshot snapshot)
    {
        lock (_syncRoot)
        {
            if (_context is null || _cancellation is null)
            {
                snapshot = default;
                return false;
            }

            snapshot = new DispatchSnapshot(
                _context.Options,
                _context.ScheduleState,
                _context.AppliedPlanRevision,
                _context.PendingPlanRevision,
                _context.PendingPublishedCycles,
                _cancellation.Token);
            return true;
        }
    }

    /// <summary>
    /// Runner 的内部可变上下文。
    /// 它只在锁保护下读写，对外线程始终通过快照访问。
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

        public int AppliedPlanRevision { get; set; }

        public int PendingPlanRevision { get; set; }

        public IReadOnlyList<VentilationCyclePlan> PendingPublishedCycles { get; set; } = Array.Empty<VentilationCyclePlan>();

        public DateTimeOffset NextTickAt { get; set; } = DateTimeOffset.Now;
    }

    private readonly record struct TickSnapshot(
        EnvironmentControlConfiguration Configuration,
        IEnvironmentControlInputSource InputSource,
        EnvironmentControlRunnerOptions Options,
        EnvironmentControlState ControllerState,
        ControlCommandExecutionSnapshot ExecutionSnapshot,
        DateTimeOffset NextTickAt,
        CancellationToken CancellationToken);

    private readonly record struct DispatchSnapshot(
        EnvironmentControlRunnerOptions Options,
        ControlCommandScheduleState ScheduleState,
        int AppliedPlanRevision,
        int PendingPlanRevision,
        IReadOnlyList<VentilationCyclePlan> PendingPublishedCycles,
        CancellationToken CancellationToken);
}
