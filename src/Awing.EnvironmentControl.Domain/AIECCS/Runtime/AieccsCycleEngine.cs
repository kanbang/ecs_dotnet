using Awing.EnvironmentControl.Domain.AIECCS.Abstractions;
using Awing.EnvironmentControl.Domain.AIECCS.Models;

namespace Awing.EnvironmentControl.Domain.AIECCS.Runtime;

public sealed class AieccsCycleEngine : IAieccsCycleEngine
{
    private readonly IEnvironmentStateEstimator _stateEstimator;
    private readonly IPhysicsStateCalculator _physicsStateCalculator;
    private readonly IPerceivedTemperatureCalculator _perceivedTemperatureCalculator;
    private readonly IDynamicParameterEstimator _dynamicParameterEstimator;
    private readonly IDemandCoordinator _demandCoordinator;
    private readonly IControlSolver _controlSolver;
    private readonly ISafetyJudge _safetyJudge;

    public AieccsCycleEngine(
        IEnvironmentStateEstimator stateEstimator,
        IPhysicsStateCalculator physicsStateCalculator,
        IPerceivedTemperatureCalculator perceivedTemperatureCalculator,
        IDynamicParameterEstimator dynamicParameterEstimator,
        IDemandCoordinator demandCoordinator,
        IControlSolver controlSolver,
        ISafetyJudge safetyJudge)
    {
        _stateEstimator = stateEstimator;
        _physicsStateCalculator = physicsStateCalculator;
        _perceivedTemperatureCalculator = perceivedTemperatureCalculator;
        _dynamicParameterEstimator = dynamicParameterEstimator;
        _demandCoordinator = demandCoordinator;
        _controlSolver = controlSolver;
        _safetyJudge = safetyJudge;
    }

    public AieccsCycleResult RunCycle(AieccsCycleInput input, AieccsCycleState? previousState = null)
    {
        var estimatedState = _stateEstimator.Estimate(input);
        var parameterEstimates = _dynamicParameterEstimator.Estimate(input, estimatedState, previousState);
        var psychrometricState = _physicsStateCalculator.Calculate(estimatedState, parameterEstimates);
        var perceivedTemperature = _perceivedTemperatureCalculator.Calculate(estimatedState, psychrometricState, parameterEstimates);
        var coordinatedDemand = _demandCoordinator.BuildDemand(
            input,
            estimatedState,
            psychrometricState,
            perceivedTemperature,
            parameterEstimates);
        var candidates = _controlSolver.Solve(coordinatedDemand, estimatedState, input.Equipment);
        var safetyDecision = _safetyJudge.Evaluate(input, coordinatedDemand, estimatedState, candidates, previousState);
        var nextState = new AieccsCycleState(
            safetyDecision.Decision,
            parameterEstimates,
            BuildCoolingConstraintState(safetyDecision.Decision, previousState?.CoolingConstraintState));

        return new AieccsCycleResult(
            estimatedState,
            psychrometricState,
            perceivedTemperature,
            parameterEstimates,
            coordinatedDemand,
            candidates,
            safetyDecision,
            nextState);
    }

    private static CoolingConstraintState BuildCoolingConstraintState(
        ControlDecision decision,
        CoolingConstraintState? previousState)
    {
        var coolingLoopEnabled = decision.CoolingCommands.Any(command =>
            string.Equals(command.DeviceId, "CoolingLoop", StringComparison.Ordinal)
            && command.Enabled);
        var wetPadEnabled = decision.CoolingCommands.Any(command =>
            string.Equals(command.DeviceId, "WetPad", StringComparison.Ordinal)
            && command.Enabled);

        return new CoolingConstraintState(
            CoolingLoopEnabled: coolingLoopEnabled,
            CoolingLoopHoldCycles: coolingLoopEnabled
                ? (previousState?.CoolingLoopEnabled == true ? previousState.CoolingLoopHoldCycles + 1 : 1)
                : 0,
            WetPadEnabled: wetPadEnabled,
            WetPadHoldCycles: wetPadEnabled
                ? (previousState?.WetPadEnabled == true ? previousState.WetPadHoldCycles + 1 : 1)
                : 0);
    }
}
