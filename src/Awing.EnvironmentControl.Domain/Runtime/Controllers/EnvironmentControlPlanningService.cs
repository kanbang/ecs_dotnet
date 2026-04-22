using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Decisions.StateMachine;
using Awing.EnvironmentControl.Domain.Runtime.Context;
using Awing.EnvironmentControl.Domain.Runtime.Planning;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 规划态服务。
/// 它不维护运行时发布状态机，只负责把当前快照解析成：
/// Context -> Decision -> CandidatePlan -> PublishedPlan 这一整套规划结果。
/// </summary>
public sealed class EnvironmentControlPlanningService
{
    private readonly ContextResolver _contextResolver;
    private readonly StateMachineDecisionEngine _decisionEngine;
    private readonly CyclePlanner _cyclePlanner;
    private readonly PlanMergeService _planMergeService;

    public EnvironmentControlPlanningService()
        : this(
            new ContextResolver(),
            new StateMachineDecisionEngine(),
            new CyclePlanner(),
            new PlanMergeService())
    {
    }

    public EnvironmentControlPlanningService(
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

    /// <summary>
    /// 基于当前快照执行一次完整规划。
    /// 适合离线分析、对照验证和直接审阅规划覆盖结果。
    /// </summary>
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
                ? snapshot.Timestamp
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
