using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.AIECCS.Runtime;
using Awing.EnvironmentControl.Domain.Runtime.Execution;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Simulation.Models;
using Awing.EnvironmentControl.Simulation.Services;

namespace Awing.EnvironmentControl.App.Services;

public sealed class SimulationSessionAppService
{
    private readonly EnvironmentSimulationEngine _engine = new();
    private readonly AieccsSimulationEngine _aieccsEngine = new(
        new AieccsCycleEngine(
            new PassThroughEnvironmentStateEstimator(),
            new V1PhysicsStateCalculator(),
            new V1PerceivedTemperatureCalculator(),
            new V1DynamicParameterEstimator(),
            new V1DemandCoordinator(new V1VentilationDemandGenerator()),
            new V1ControlSolver(),
            new ApproveFirstCandidateSafetyJudge()));

    public EnvironmentSimulationSession CreateSession(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput input,
        EnvironmentSimulationSignalProfile signalProfile,
        int simulationStepSeconds,
        double playbackSpeed,
        int planningCycleCount,
        DateTimeOffset startTime)
    {
        var session = _engine.CreateSession(
            configuration,
            input,
            signalProfile,
            new EnvironmentSimulationOptions
            {
                StartTime = startTime,
                SimulationStep = TimeSpan.FromSeconds(simulationStepSeconds),
                PlaybackSpeed = playbackSpeed,
                PlanningCycleCount = planningCycleCount,
                FreezeLeadTime = TimeSpan.FromSeconds(15),
                AirInletLeadTime = TimeSpan.FromSeconds(5),
                MaxHistoryEntries = 720
            });

        session.Status = EnvironmentSimulationStatus.Stopped;
        return session;
    }

    public void UpdateSessionOptions(
        EnvironmentSimulationSession session,
        EnvironmentControlInput input,
        EnvironmentSimulationSignalProfile signalProfile,
        int simulationStepSeconds,
        double playbackSpeed,
        int planningCycleCount)
    {
        session.InputSource.Update(input, signalProfile, session.TimeSource.CurrentTime);
        session.Options = new EnvironmentSimulationOptions
        {
            StartTime = session.Options.StartTime,
            SimulationStep = TimeSpan.FromSeconds(simulationStepSeconds),
            PlaybackSpeed = playbackSpeed,
            PlanningCycleCount = planningCycleCount,
            FreezeLeadTime = session.Options.FreezeLeadTime,
            AirInletLeadTime = session.Options.AirInletLeadTime,
            MaxHistoryEntries = session.Options.MaxHistoryEntries
        };
    }

    public EnvironmentControlTickResult Step(EnvironmentSimulationSession session) =>
        StepBoth(session);

    public void Advance(EnvironmentSimulationSession session, int steps)
    {
        for (var index = 0; index < steps; index++)
        {
            StepBoth(session);
        }
    }

    public IReadOnlyList<ControlCommand> AdvanceExecution(EnvironmentSimulationSession session, DateTimeOffset targetTime) =>
        _engine.AdvanceExecution(session, targetTime);

    private EnvironmentControlTickResult StepBoth(EnvironmentSimulationSession session)
    {
        var tick = _engine.Step(session);
        _aieccsEngine.Step(session);
        return tick;
    }
}
