using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Runtime.Controllers;
using Awing.EnvironmentControl.Validation.Models;

namespace Awing.EnvironmentControl.Validation.Services;

public sealed class EnvironmentSimulationEngine
{
    private readonly IEnvironmentController _controller;

    public EnvironmentSimulationEngine()
        : this(new EnvironmentController())
    {
    }

    public EnvironmentSimulationEngine(IEnvironmentController controller)
    {
        _controller = controller;
    }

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
            Options = options,
            Status = EnvironmentSimulationStatus.Stopped,
            CurrentState = EnvironmentControlState.Empty
        };
    }

    public EnvironmentControlTickResult Step(EnvironmentSimulationSession session)
    {
        var input = session.InputSource.CreateInputFrame(session.TimeSource.CurrentTime);
        var tick = _controller.Tick(
            session.Configuration,
            input,
            session.CurrentState,
            session.Options.ToPlannerOptions());

        session.LastInputFrame = input;
        session.LastTickResult = tick;
        session.CurrentState = tick.StateAfter;
        session.TickHistory.Add(tick);

        while (session.TickHistory.Count > session.Options.MaxHistoryEntries)
        {
            session.TickHistory.RemoveAt(0);
        }

        session.TimeSource.Advance(session.Options.SimulationStep);
        return tick;
    }
}
