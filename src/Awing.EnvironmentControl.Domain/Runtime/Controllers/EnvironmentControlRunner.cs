using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Execution;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 环控实时运行宿主。
/// 它把 <see cref="EnvironmentController"/> 与 <see cref="IControlCommandScheduler"/> 封装起来，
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
