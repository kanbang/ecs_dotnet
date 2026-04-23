using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Controllers;
using Awing.EnvironmentControl.Domain.Runtime.Execution;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Simulation.Models;

namespace Awing.EnvironmentControl.Simulation.Services;

public sealed class EnvironmentSimulationEngine
{
    private readonly IEnvironmentControlService _service;
    private readonly IControlCommandScheduler _commandScheduler;

    public EnvironmentSimulationEngine()
        : this(new EnvironmentControlService(), new ControlCommandScheduler())
    {
    }

    public EnvironmentSimulationEngine(IEnvironmentControlService service, IControlCommandScheduler? commandScheduler = null)
    {
        _service = service;
        _commandScheduler = commandScheduler ?? new ControlCommandScheduler();
    }

#pragma warning disable CS0618
    [Obsolete("Prefer the EnvironmentControlInput overload.")]
    public EnvironmentSimulationSession CreateSession(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlScenario scenario,
        EnvironmentSimulationSignalProfile? signalProfile = null,
        EnvironmentSimulationOptions? options = null)
    {
        options ??= new EnvironmentSimulationOptions();

        return new EnvironmentSimulationSession
        {
            Configuration = configuration,
            TimeSource = new SimulationTimeSource(options.StartTime),
            InputSource = new ScenarioEnvironmentInputSource(scenario, options.StartTime, signalProfile),
            CommandScheduler = _commandScheduler,
            Options = options,
            Status = EnvironmentSimulationStatus.Stopped,
            CurrentState = EnvironmentControlState.Empty
        };
    }
#pragma warning restore CS0618

    public EnvironmentSimulationSession CreateSession(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput input,
        EnvironmentSimulationSignalProfile? signalProfile = null,
        EnvironmentSimulationOptions? options = null)
    {
        options ??= new EnvironmentSimulationOptions();

        return new EnvironmentSimulationSession
        {
            Configuration = configuration,
            TimeSource = new SimulationTimeSource(options.StartTime),
            InputSource = new ScenarioEnvironmentInputSource(input, options.StartTime, signalProfile),
            CommandScheduler = _commandScheduler,
            Options = options,
            Status = EnvironmentSimulationStatus.Stopped,
            CurrentState = EnvironmentControlState.Empty
        };
    }

    public EnvironmentControlTickResult Step(EnvironmentSimulationSession session)
    {
        var input = session.InputSource.CreateInputFrame(session.TimeSource.CurrentTime);
        var tick = _service.Tick(
            session.Configuration,
            input,
            session.CurrentState,
            session.Options.ToPlannerOptions());

        session.LastInputFrame = input;
        session.LastTickResult = tick;
        session.CurrentState = tick.StateAfter;
        session.CommandScheduleState = session.CommandScheduleState.Commands.Count == 0
            ? session.CommandScheduler.Initialize(tick.PlannedCycles, tick.Timestamp)
            : session.CommandScheduler.UpdatePlan(session.CommandScheduleState, tick.PlannedCycles, tick.Timestamp).NextState;
        session.TickHistory.Add(tick);

        while (session.TickHistory.Count > session.Options.MaxHistoryEntries)
        {
            session.TickHistory.RemoveAt(0);
        }

        session.TimeSource.Advance(session.Options.SimulationStep);
        return tick;
    }

    /// <summary>
    /// 推进独立执行时钟，并返回截至 now 到时的命令。
    /// 该方法可由 UI/宿主以 20ms~50ms 频率调用，而无需提升仿真 Tick 频率。
    /// </summary>
    public IReadOnlyList<ControlCommand> AdvanceExecution(EnvironmentSimulationSession session, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(session);

        var dispatch = session.CommandScheduler.AdvanceTo(session.CommandScheduleState, now);
        session.CommandScheduleState = dispatch.NextState;

        if (dispatch.DueCommands.Count > 0)
        {
            session.DispatchedCommands.AddRange(dispatch.DueCommands);
        }

        return dispatch.DueCommands;
    }
}
