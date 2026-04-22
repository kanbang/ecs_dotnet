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
/// 和 <see cref="EnvironmentController"/> 的区别是：它不产出 TickResult，不维护运行态发布视角。
/// </summary>
public sealed class EnvironmentControlPlanner : IEnvironmentControlPlanner
{
    private readonly ContextResolver _contextResolver;
    private readonly StateMachineDecisionEngine _decisionEngine;
    private readonly CyclePlanner _cyclePlanner;
    private readonly PlanMergeService _planMergeService;
    private readonly EnvironmentControlComposer _composer;

    public EnvironmentControlPlanner()
        : this(
            new ContextResolver(),
            new StateMachineDecisionEngine(),
            new CyclePlanner(),
            new PlanMergeService())
    {
    }

    public EnvironmentControlPlanner(
        ContextResolver contextResolver,
        StateMachineDecisionEngine decisionEngine,
        CyclePlanner cyclePlanner,
        PlanMergeService planMergeService)
    {
        _contextResolver = contextResolver;
        _decisionEngine = decisionEngine;
        _cyclePlanner = cyclePlanner;
        _planMergeService = planMergeService;
        _composer = new EnvironmentControlComposer(
            _contextResolver,
            _decisionEngine,
            _cyclePlanner,
            _planMergeService);
    }

    /// <inheritdoc />
    public VentilationPlanningResult Plan(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState? currentState = null,
        VentilationPlan? currentPlan = null,
        EnvironmentControlPlannerOptions? options = null)
    {
        currentState ??= VentilationControlState.Empty;
        options ??= new EnvironmentControlPlannerOptions();

        var composition = _composer.Compose(configuration, snapshot, currentState, currentPlan, options);
        var context = composition.Context;
        var decision = composition.Decision;
        var candidatePlan = composition.CandidatePlan;
        var publishedPlan = composition.PublishedPlan;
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

    /// <inheritdoc />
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

    /// <summary>
    /// 把本轮规划结果沉淀成下一拍可复用的 planning state。
    /// 这里记录的是规划态记忆，而不是运行态已发布周期视角。
    /// </summary>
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

    /// <summary>
    /// 计算下一拍交替风机槽位。
    /// 只有当前执行目标真的包含交替风机且要求交替运行时，槽位才会向前推进。
    /// </summary>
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
