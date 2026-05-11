using Awing.EnvironmentControl.Domain.AIECCS.Models;

namespace Awing.EnvironmentControl.Domain.AIECCS.Abstractions;

public interface IAieccsCycleEngine
{
    AieccsCycleResult RunCycle(AieccsCycleInput input, AieccsCycleState? previousState = null);
}

public interface IEnvironmentStateEstimator
{
    EstimatedEnvironmentState Estimate(AieccsCycleInput input);
}

public interface IPhysicsStateCalculator
{
    PsychrometricState Calculate(EstimatedEnvironmentState state, IReadOnlyDictionary<string, ParameterEstimate> parameters);
}

public interface IPerceivedTemperatureCalculator
{
    PerceivedTemperature Calculate(
        EstimatedEnvironmentState state,
        PsychrometricState psychrometricState,
        IReadOnlyDictionary<string, ParameterEstimate> parameters);
}

public interface IDynamicParameterEstimator
{
    IReadOnlyDictionary<string, ParameterEstimate> Estimate(
        AieccsCycleInput input,
        EstimatedEnvironmentState state,
        AieccsCycleState? previousState);
}

public interface IVentilationDemandGenerator
{
    VentilationDemand Generate(
        AieccsCycleInput input,
        EstimatedEnvironmentState state,
        PsychrometricState psychrometricState,
        PerceivedTemperature perceivedTemperature,
        IReadOnlyDictionary<string, ParameterEstimate> parameters);
}

public interface IDemandCoordinator
{
    CoordinatedDemand BuildDemand(
        AieccsCycleInput input,
        EstimatedEnvironmentState state,
        PsychrometricState psychrometricState,
        PerceivedTemperature perceivedTemperature,
        IReadOnlyDictionary<string, ParameterEstimate> parameters);
}

public interface IControlSolver
{
    IReadOnlyList<ControlCandidate> Solve(
        CoordinatedDemand demand,
        EstimatedEnvironmentState state,
        EquipmentStatusSnapshot equipment);
}

public interface ISafetyJudge
{
    SafetyDecision Evaluate(
        AieccsCycleInput input,
        CoordinatedDemand demand,
        EstimatedEnvironmentState state,
        IReadOnlyList<ControlCandidate> candidates,
        AieccsCycleState? previousState);
}
