using Awing.EnvironmentControl.Domain.AIECCS.Models;

namespace Awing.EnvironmentControl.Simulation.Models;

public sealed class AieccsSimulationState
{
    public AieccsCycleState CurrentState { get; set; } = new(null, new Dictionary<string, ParameterEstimate>());
    public AieccsCycleResult? LastResult { get; set; }
    public List<AieccsCycleResult> History { get; } = [];
}
