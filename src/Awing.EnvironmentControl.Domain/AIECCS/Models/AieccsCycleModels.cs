namespace Awing.EnvironmentControl.Domain.AIECCS.Models;

public sealed record AieccsCycleState(
    ControlDecision? LastDecision,
    IReadOnlyDictionary<string, ParameterEstimate> DynamicParameterEstimates,
    CoolingConstraintState? CoolingConstraintState = null);

public sealed record CoolingConstraintState(
    bool CoolingLoopEnabled,
    int CoolingLoopHoldCycles,
    bool WetPadEnabled,
    int WetPadHoldCycles);

public sealed record SafetyDecision(
    bool Approved,
    ControlDecision Decision,
    IReadOnlyList<string> Reasons);

public sealed record AieccsCycleResult(
    EstimatedEnvironmentState EstimatedState,
    PsychrometricState PsychrometricState,
    PerceivedTemperature PerceivedTemperature,
    IReadOnlyDictionary<string, ParameterEstimate> DynamicParameterEstimates,
    CoordinatedDemand CoordinatedDemand,
    IReadOnlyList<ControlCandidate> Candidates,
    SafetyDecision SafetyDecision,
    AieccsCycleState NextState);
