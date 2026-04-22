using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Runtime.Context;
using Awing.EnvironmentControl.Domain.Runtime.Planning;
using Awing.EnvironmentControl.Domain.Decisions.StateMachine;

namespace Awing.EnvironmentControl.Validation.Services;

/// <summary>
/// 状态机版规划服务。
/// 结构上与现有 EnvironmentControlPlanningService 对齐，便于并排比较两套设计。
/// </summary>
public sealed class StateMachineEnvironmentControlPlanningService
{
    private readonly ContextResolver _contextResolver;
    private readonly StateMachineDecisionEngine _decisionEngine;
    private readonly CyclePlanner _cyclePlanner;
    private readonly PlanMergeService _planMergeService;

    public StateMachineEnvironmentControlPlanningService()
        : this(
            new ContextResolver(),
            new StateMachineDecisionEngine(),
            new CyclePlanner(),
            new PlanMergeService())
    {
    }

    public StateMachineEnvironmentControlPlanningService(
        ContextResolver contextResolver,
        StateMachineDecisionEngine decisionEngine,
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
        var publishedPlan = _planMergeService.Merge(configuration, currentPlan, candidatePlan, snapshot.Timestamp, options.FreezeLeadTime);
        var nextState = BuildNextState(currentState, snapshot, decision, publishedPlan);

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
        EnvironmentControlSnapshot snapshot,
        VentilationDecision decision,
        VentilationPlan publishedPlan)
    {
        var firstCycle = publishedPlan.Cycles
            .OrderBy(cycle => cycle.StartTime)
            .FirstOrDefault();

        return new VentilationControlState
        {
            PreviousFinalDemandAirVolume = decision.FinalDemandAirVolume,
            PreviousIndoorAverageTemperature = snapshot.IndoorAvgTemp ?? currentState.PreviousIndoorAverageTemperature,
            CurrentMode = decision.Mode,
            CurrentLevel = decision.TargetLevel,
            CurrentExecutionPhase = decision.ExecutionPhase,
            CurrentVariableFanFrequency = firstCycle?.VariableFanFrequency ?? currentState.CurrentVariableFanFrequency,
            CurrentAirInletOpening = firstCycle?.AirInletOpeningPercent ?? currentState.CurrentAirInletOpening,
            CurrentAlternateSlot = ResolveNextAlternateSlot(currentState.CurrentAlternateSlot, decision.ExecutionTarget),
            CurrentPlanRevision = publishedPlan.PlanRevision,
            LastModeOrLevelChangeTimestamp = !string.Equals(currentState.CurrentLevel, decision.TargetLevel, StringComparison.Ordinal)
                || currentState.CurrentMode != decision.Mode
                ? firstCycle?.StartTime
                : currentState.LastModeOrLevelChangeTimestamp,
            LastAirVolumeChangeTimestamp = currentState.PreviousFinalDemandAirVolume != decision.FinalDemandAirVolume
                ? firstCycle?.StartTime
                : currentState.LastAirVolumeChangeTimestamp,
            MiniTrend = decision.MiniTrend,
            TranMiniAdjustmentTrend = decision.TranMiniAdjustmentTrend,
            LongitudinalAdjustmentTrend = decision.LongitudinalAdjustmentTrend,
            CrossModeTransition = decision.CrossModeTransition,
            EquipmentStates = currentState.EquipmentStates
        };
    }

    private static int ResolveNextAlternateSlot(int currentAlternateSlot, VentilationExecutionTarget target)
    {
        var alternateFanCount = target.TransitionalLevel?.FanUnitList.Count(fan => fan.OperationMode == FanOperationMode.Alternately) ?? 0;
        if (alternateFanCount == 0 || target.AlternateRunCount <= 0)
        {
            return currentAlternateSlot;
        }

        return (currentAlternateSlot + target.AlternateRunCount) % alternateFanCount;
    }
}
