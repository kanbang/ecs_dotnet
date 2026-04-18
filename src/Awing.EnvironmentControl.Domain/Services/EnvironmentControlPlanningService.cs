using Awing.EnvironmentControl.Domain.Models;

namespace Awing.EnvironmentControl.Domain.Services;

public sealed class EnvironmentControlPlanningService
{
    private readonly ContextResolver _contextResolver;
    private readonly DecisionEngine _decisionEngine;
    private readonly CyclePlanner _cyclePlanner;
    private readonly PlanMergeService _planMergeService;

    public EnvironmentControlPlanningService()
        : this(
            new ContextResolver(),
            new DecisionEngine(),
            new CyclePlanner(),
            new PlanMergeService())
    {
    }

    public EnvironmentControlPlanningService(
        ContextResolver contextResolver,
        DecisionEngine decisionEngine,
        CyclePlanner cyclePlanner,
        PlanMergeService planMergeService)
    {
        _contextResolver = contextResolver;
        _decisionEngine = decisionEngine;
        _cyclePlanner = cyclePlanner;
        _planMergeService = planMergeService;
    }

    public VentilationPlanningResult Plan(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState? currentState = null,
        VentilationPlan? currentPlan = null,
        EnvironmentControlPlannerOptions? options = null)
    {
        currentState ??= VentilationControlState.Empty;
        options ??= new EnvironmentControlPlannerOptions();

        var context = _contextResolver.Resolve(configuration, snapshot, options);
        var decision = _decisionEngine.Decide(configuration, snapshot, currentState, context);
        var nextPlanRevision = Math.Max(currentState.CurrentPlanRevision, currentPlan?.PlanRevision ?? 0) + 1;
        var candidatePlan = _cyclePlanner.BuildCandidatePlan(configuration, snapshot, currentState, decision, options, nextPlanRevision);
        var publishedPlan = _planMergeService.Merge(currentPlan, candidatePlan, snapshot.Timestamp, options.FreezeLeadTime);
        var nextState = BuildNextState(currentState, decision, publishedPlan);

        return new VentilationPlanningResult
        {
            Snapshot = snapshot,
            Context = context,
            Decision = decision,
            CandidatePlan = candidatePlan,
            PublishedPlan = publishedPlan,
            NextState = nextState
        };
    }

    public VentilationPlanningResult Plan(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlScenario scenario,
        VentilationControlState? currentState = null,
        VentilationPlan? currentPlan = null,
        EnvironmentControlPlannerOptions? options = null)
    {
        var snapshot = scenario.ToSnapshot(configuration);
        return Plan(configuration, snapshot, currentState, currentPlan, options);
    }

    private static VentilationControlState BuildNextState(
        VentilationControlState currentState,
        VentilationDecision decision,
        VentilationPlan publishedPlan)
    {
        var firstCycle = publishedPlan.Cycles
            .OrderBy(cycle => cycle.StartTime)
            .FirstOrDefault();

        return new VentilationControlState
        {
            PreviousFinalDemandAirVolume = decision.FinalDemandAirVolume,
            CurrentMode = decision.Mode,
            CurrentLevel = decision.TargetLevel,
            CurrentExecutionPhase = decision.ExecutionPhase,
            CurrentVariableFanFrequency = firstCycle?.VariableFanFrequency ?? currentState.CurrentVariableFanFrequency,
            CurrentAirInletOpening = firstCycle?.AirInletOpeningPercent ?? currentState.CurrentAirInletOpening,
            CurrentAlternateSlot = currentState.CurrentAlternateSlot,
            CurrentPlanRevision = publishedPlan.PlanRevision,
            EquipmentStates = currentState.EquipmentStates
        };
    }
}
