using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Decisions.StateMachine;
using Awing.EnvironmentControl.Domain.Runtime.Context;
using Awing.EnvironmentControl.Domain.Runtime.Execution;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Runtime.Planning;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 统一的单次环控服务。
/// 它把上下文解析、状态机决策、周期规划、发布合并和状态回写串成一条唯一主链。
/// </summary>
public sealed class EnvironmentControlService : IEnvironmentControlService
{
    private readonly ContextResolver _contextResolver;
    private readonly StateMachineDecisionEngine _decisionEngine;
    private readonly CyclePlanner _cyclePlanner;
    private readonly PlanMergeService _planMergeService;

    public EnvironmentControlService()
        : this(
            new ContextResolver(),
            new StateMachineDecisionEngine(),
            new CyclePlanner(),
            new PlanMergeService())
    {
    }

    public EnvironmentControlService(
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

    /// <inheritdoc />
    public EnvironmentControlTickResult Tick(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput input,
        EnvironmentControlState state,
        ControlCommandExecutionSnapshot? executionSnapshot = null,
        EnvironmentControlPlannerOptions? options = null)
    {
        options ??= new EnvironmentControlPlannerOptions();
        executionSnapshot ??= ControlCommandExecutionSnapshot.Empty;

        var planningState = ToPlanningState(state);
        var currentPlan = ToPlan(state);
        var composition = Compose(configuration, input, planningState, currentPlan, executionSnapshot, options);
        var publishedCycles = composition.MergeResult.PublishedPlan.Cycles;
        var currentCycle = ResolveCurrentCycle(publishedCycles, input.Timestamp);
        var nextState = BuildRuntimeState(
            configuration,
            state,
            input,
            composition.Decision,
            composition.MergeResult,
            publishedCycles,
            currentCycle);
        var events = EnvironmentControlEventBuilder.BuildEvents(
            state,
            nextState,
            publishedCycles,
            currentCycle,
            composition.CandidatePlan,
            composition.MergeResult.PublishedPlan,
            input.Timestamp,
            composition.Decision.TriggeredRules);

        return new EnvironmentControlTickResult
        {
            Timestamp = input.Timestamp,
            InputFrame = input,
            StateBefore = state,
            StateAfter = nextState,
            Context = composition.Context,
            DesiredMode = composition.Decision.DesiredMode,
            Mode = composition.Decision.Mode,
            Level = composition.Decision.TargetLevel,
            RequestedLevel = composition.Decision.RequestedLevel,
            ExecutionPhase = composition.Decision.ExecutionPhase,
            RawDemandAirVolume = composition.Decision.RawDemandAirVolume,
            ConstrainedDemandAirVolume = composition.Decision.ConstrainedDemandAirVolume,
            SelectedDemandAirVolume = composition.Decision.SelectedDemandAirVolume,
            ExecutedAirVolume = currentCycle?.PlannedAirVolume
                ?? composition.MergeResult.ActiveCycleResult.EffectivePlannedAirVolume
                ?? composition.Decision.ExecutedAirVolume,
            PlannedAirVolume = currentCycle?.PlannedAirVolume ?? publishedCycles.FirstOrDefault()?.PlannedAirVolume,
            CurrentCycle = currentCycle,
            PlannedCycles = publishedCycles,
            Commands = composition.MergeResult.PublishedPlan.Cycles.SelectMany(cycle => cycle.Commands).OrderBy(command => command.Timestamp).ToList(),
            Events = events,
            TriggeredRules = composition.Decision.TriggeredRules,
            Reason = composition.Decision.Reason
        };
    }

    /// <inheritdoc />
    public VentilationPlanningResult Plan(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput input,
        VentilationControlState? currentState = null,
        VentilationPlan? currentPlan = null,
        ControlCommandExecutionSnapshot? executionSnapshot = null,
        EnvironmentControlPlannerOptions? options = null)
    {
        currentState ??= VentilationControlState.Empty;
        options ??= new EnvironmentControlPlannerOptions();
        executionSnapshot ??= ControlCommandExecutionSnapshot.Empty;

        var composition = Compose(configuration, input, currentState, currentPlan, executionSnapshot, options);
        var nextState = BuildPlanningState(currentState, input, composition.Decision, composition.MergeResult);

        return new VentilationPlanningResult
        {
            Input = input,
            Context = composition.Context,
            Decision = composition.Decision,
            CandidatePlan = composition.CandidatePlan,
            PublishedPlan = composition.MergeResult.PublishedPlan,
            NextState = nextState
        };
    }

    /// <summary>
    /// 在统一服务内部执行一轮“上下文解析 -> 状态机决策 -> 候选计划生成 -> 发布计划合并”。
    /// 它只负责产出规划态结果，不处理 StateAfter、TickResult 和事件投影。
    /// </summary>
    private CompositionResult Compose(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput input,
        VentilationControlState currentState,
        VentilationPlan? currentPlan,
        ControlCommandExecutionSnapshot executionSnapshot,
        EnvironmentControlPlannerOptions options)
    {
        var context = _contextResolver.Resolve(configuration, input, options);
        var decision = _decisionEngine.Decide(configuration, input, currentState, context);
        var nextPlanRevision = Math.Max(currentState.CurrentPlanRevision, currentPlan?.PlanRevision ?? 0) + 1;
        var candidatePlan = _cyclePlanner.BuildCandidatePlan(configuration, input, currentState, decision, options, nextPlanRevision);
        var mergeResult = _planMergeService.Merge(configuration, currentPlan, candidatePlan, input.Timestamp, options.FreezeLeadTime, executionSnapshot);

        return new CompositionResult(context, decision, candidatePlan, mergeResult);
    }

    /// <summary>
    /// 将运行态裁剪成决策/规划真正需要的状态子集。
    /// </summary>
    private static VentilationControlState ToPlanningState(EnvironmentControlState state) =>
        new()
        {
            PreviousDemandAirVolume = state.PreviousDemandAirVolume,
            PreviousExecutedAirVolume = state.PreviousExecutedAirVolume,
            PreviousIndoorAverageTemperature = state.PreviousIndoorAverageTemperature,
            CurrentMode = state.CurrentMode,
            CurrentLevel = state.CurrentLevel,
            CurrentExecutionPhase = state.CurrentExecutionPhase,
            CurrentVariableFanFrequency = state.CurrentVariableFanFrequency,
            CurrentAirInletOpening = state.CurrentAirInletOpeningPercent,
            CurrentAlternateSlot = state.CurrentAlternateSlot,
            CurrentPlanRevision = state.CurrentPlanRevision,
            LastModeOrLevelChangeTimestamp = state.LastModeOrLevelChangeTimestamp,
            LastAirVolumeChangeTimestamp = state.LastAirVolumeChangeTimestamp,
            MiniTrend = state.MiniTrend,
            TranMiniAdjustmentTrend = state.TranMiniAdjustmentTrend,
            LongitudinalAdjustmentTrend = state.LongitudinalAdjustmentTrend,
            CrossModeTransition = state.CrossModeTransition,
            EquipmentStates = state.EquipmentStates
        };

    /// <summary>
    /// 将运行态中已发布周期重新包装成规划态。
    /// </summary>
    private static VentilationPlan? ToPlan(EnvironmentControlState state)
    {
        if (state.PublishedCycles.Count == 0)
        {
            return null;
        }

        return new VentilationPlan
        {
            PlanRevision = state.CurrentPlanRevision,
            GeneratedAt = state.CurrentCycleStartTime ?? state.PublishedCycles.Min(cycle => cycle.StartTime),
            FreezeLeadTime = state.FreezeLeadTime,
            Cycles = state.PublishedCycles
        };
    }

    /// <summary>
    /// 将本轮规划结果沉淀成下一拍可复用的规划态。
    /// </summary>
    private static VentilationControlState BuildPlanningState(
        VentilationControlState currentState,
        EnvironmentControlInput input,
        VentilationDecision decision,
        VentilationPlanMergeResult mergeResult)
    {
        var publishedPlan = mergeResult.PublishedPlan;
        var firstCycle = publishedPlan.Cycles
            .OrderBy(cycle => cycle.StartTime)
            .FirstOrDefault();
        var selectedDemandAirVolume = decision.SelectedDemandAirVolume;
        var effectiveExecutedAirVolume = mergeResult.ActiveCycleResult.EffectivePlannedAirVolume ?? decision.ExecutedAirVolume;
        var writeback = BuildCommonWritebackState(
            input,
            decision,
            currentState.PreviousDemandAirVolume,
            selectedDemandAirVolume);

        return new VentilationControlState
        {
            PreviousDemandAirVolume = selectedDemandAirVolume,
            PreviousExecutedAirVolume = effectiveExecutedAirVolume,
            PreviousIndoorAverageTemperature = input.IndoorAvgTemp ?? currentState.PreviousIndoorAverageTemperature,
            CurrentMode = decision.Mode,
            CurrentLevel = decision.TargetLevel,
            CurrentExecutionPhase = decision.ExecutionPhase,
            CurrentVariableFanFrequency = firstCycle?.VariableFanFrequency ?? currentState.CurrentVariableFanFrequency,
            CurrentAirInletOpening = firstCycle?.AirInletOpeningPercent ?? currentState.CurrentAirInletOpening,
            CurrentAlternateSlot = currentState.CurrentAlternateSlot,
            CurrentPlanRevision = publishedPlan.PlanRevision,
            LastModeOrLevelChangeTimestamp = !string.Equals(currentState.CurrentLevel, decision.TargetLevel, StringComparison.Ordinal)
                || currentState.CurrentMode != decision.Mode
                ? firstCycle?.StartTime
                : currentState.LastModeOrLevelChangeTimestamp,
            LastAirVolumeChangeTimestamp = writeback.LastAirVolumeChangeTimestamp ?? currentState.LastAirVolumeChangeTimestamp,
            MiniTrend = writeback.MiniTrend,
            TranMiniAdjustmentTrend = writeback.TranMiniAdjustmentTrend,
            LongitudinalAdjustmentTrend = writeback.LongitudinalAdjustmentTrend,
            CrossModeTransition = writeback.CrossModeTransition,
            EquipmentStates = currentState.EquipmentStates
        };
    }

    /// <summary>
    /// 将本轮决策结果沉淀回运行态。
    /// </summary>
    private static EnvironmentControlState BuildRuntimeState(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlState previousState,
        EnvironmentControlInput input,
        VentilationDecision decision,
        VentilationPlanMergeResult mergeResult,
        IReadOnlyList<VentilationCyclePlan> publishedCycles,
        VentilationCyclePlan? currentCycle)
    {
        var publishedPlan = mergeResult.PublishedPlan;
        var activeCycleAfterMerge = mergeResult.ActiveCycleResult.FinalCycle;
        var currentCycleMatchesAdjustedCycle = currentCycle is not null
            && activeCycleAfterMerge is not null
            && currentCycle.CycleId == activeCycleAfterMerge.CycleId;
        var effectiveExecutedAirVolume = currentCycleMatchesAdjustedCycle
            ? mergeResult.ActiveCycleResult.EffectivePlannedAirVolume ?? currentCycle?.PlannedAirVolume ?? decision.ExecutedAirVolume
            : currentCycle?.PlannedAirVolume
                ?? mergeResult.ActiveCycleResult.EffectivePlannedAirVolume
                ?? decision.ExecutedAirVolume;
        var effectiveEndTime = currentCycleMatchesAdjustedCycle
            ? mergeResult.ActiveCycleResult.EffectiveEndTime ?? currentCycle?.EndTime ?? previousState.CurrentCycleEndTime
            : currentCycle?.EndTime
                ?? mergeResult.ActiveCycleResult.EffectiveEndTime
                ?? previousState.CurrentCycleEndTime;
        var writeback = BuildCommonWritebackState(
            input,
            decision,
            previousState.PreviousDemandAirVolume,
            decision.SelectedDemandAirVolume);
        var nextAlternateSlot = ResolveNextRuntimeAlternateSlot(configuration, previousState, currentCycle, input.Timestamp);

        return new EnvironmentControlState
        {
            CurrentMode = decision.Mode,
            CurrentLevel = decision.TargetLevel,
            CurrentExecutionPhase = decision.ExecutionPhase,
            CurrentCycleSequence = currentCycle?.CycleSequence ?? previousState.CurrentCycleSequence,
            CurrentCycleStartTime = currentCycle?.StartTime ?? previousState.CurrentCycleStartTime,
            CurrentCycleEndTime = effectiveEndTime,
            FreezeLeadTime = publishedPlan.FreezeLeadTime,
            PreviousDemandAirVolume = decision.SelectedDemandAirVolume,
            PreviousExecutedAirVolume = effectiveExecutedAirVolume,
            PreviousIndoorAverageTemperature = input.IndoorAvgTemp ?? previousState.PreviousIndoorAverageTemperature,
            CurrentAirInletOpeningPercent = currentCycle?.AirInletOpeningPercent ?? previousState.CurrentAirInletOpeningPercent,
            CurrentVariableFanFrequency = currentCycle?.VariableFanFrequency ?? previousState.CurrentVariableFanFrequency,
            CurrentAlternateSlot = nextAlternateSlot,
            CurrentPlanRevision = publishedPlan.PlanRevision,
            LastModeOrLevelChangeTimestamp = HasModeOrLevelChanged(previousState, decision)
                ? currentCycle?.StartTime ?? previousState.CurrentCycleStartTime ?? DateTimeOffset.MinValue
                : previousState.LastModeOrLevelChangeTimestamp,
            LastAirVolumeChangeTimestamp = writeback.LastAirVolumeChangeTimestamp ?? previousState.LastAirVolumeChangeTimestamp,
            MiniTrend = writeback.MiniTrend,
            TranMiniAdjustmentTrend = writeback.TranMiniAdjustmentTrend,
            LongitudinalAdjustmentTrend = writeback.LongitudinalAdjustmentTrend,
            CrossModeTransition = writeback.CrossModeTransition,
            PublishedCycles = publishedCycles,
            EquipmentStates = previousState.EquipmentStates
        };
    }

    /// <summary>
    /// 在已发布时间线上找到当前所在周期。
    /// </summary>
    private static VentilationCyclePlan? ResolveCurrentCycle(
        IReadOnlyList<VentilationCyclePlan> cycles,
        DateTimeOffset timestamp) =>
        cycles.FirstOrDefault(cycle => cycle.StartTime <= timestamp && cycle.EndTime > timestamp)
        ?? cycles.FirstOrDefault(cycle => cycle.StartTime > timestamp);

    /// <summary>
    /// 计算下一拍交替风机槽位。
    /// </summary>
    private static CommonWritebackState BuildCommonWritebackState(
        EnvironmentControlInput input,
        VentilationDecision decision,
        double? previousDemand,
        double? currentDemand) =>
        new(
            HasDemandChanged(previousDemand, currentDemand) ? input.Timestamp : null,
            decision.MiniTrend,
            decision.TranMiniAdjustmentTrend,
            decision.LongitudinalAdjustmentTrend,
            decision.CrossModeTransition);

    private static int ResolveNextRuntimeAlternateSlot(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlState previousState,
        VentilationCyclePlan? currentCycle,
        DateTimeOffset now)
    {
        var previousCycle = ResolveRecordedCurrentCycle(previousState);
        if (previousCycle is null || currentCycle is null)
        {
            return previousState.CurrentAlternateSlot;
        }

        if (previousCycle.CycleId == currentCycle.CycleId || previousState.CurrentCycleEndTime is null || now < previousState.CurrentCycleEndTime.Value)
        {
            return previousState.CurrentAlternateSlot;
        }

        var alternateFanCount = AlternateSlotPlanner.ResolveAlternatingFanCount(configuration, previousCycle);
        return AlternateSlotPlanner.Advance(previousState.CurrentAlternateSlot, alternateFanCount, previousCycle.AlternateRunCount);
    }

    private static VentilationCyclePlan? ResolveRecordedCurrentCycle(EnvironmentControlState state) =>
        state.PublishedCycles.FirstOrDefault(cycle =>
            cycle.StartTime == state.CurrentCycleStartTime
            && cycle.EndTime == state.CurrentCycleEndTime
            && cycle.CycleSequence == state.CurrentCycleSequence);

    /// <summary>
    /// 判断本拍是否发生模式或档位切换。
    /// </summary>
    private static bool HasModeOrLevelChanged(EnvironmentControlState previousState, VentilationDecision decision) =>
        previousState.CurrentMode != decision.Mode
        || !string.Equals(previousState.CurrentLevel, decision.TargetLevel, StringComparison.Ordinal);

    /// <summary>
    /// 判断闭环需求风量是否发生变化。
    /// </summary>
    private static bool HasDemandChanged(double? previousDemand, double? nextDemand)
    {
        if (previousDemand is null || nextDemand is null)
        {
            return nextDemand is not null;
        }

        return Math.Abs(previousDemand.Value - nextDemand.Value) > 1;
    }

    private sealed record CommonWritebackState(
        DateTimeOffset? LastAirVolumeChangeTimestamp,
        MiniVentilationTrendState? MiniTrend,
        VentilationAdjustmentTrendState? TranMiniAdjustmentTrend,
        VentilationAdjustmentTrendState? LongitudinalAdjustmentTrend,
        CrossModeTransitionState? CrossModeTransition);

    private sealed record CompositionResult(
        ResolvedVentilationContext Context,
        VentilationDecision Decision,
        VentilationPlan CandidatePlan,
        VentilationPlanMergeResult MergeResult);
}
