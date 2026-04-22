using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Decisions.Legacy;
using Awing.EnvironmentControl.Domain.Runtime.Context;
using Awing.EnvironmentControl.Domain.Runtime.Planning;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 运行态控制主入口。
/// 每次 Tick 都会把“当前输入 + 上一拍状态”串成一次完整闭环：
/// 输入快照 -> 上下文解析 -> 决策 -> 候选计划 -> 发布计划 -> 运行态回写 -> 事件流。
/// </summary>
public sealed class EnvironmentController : IEnvironmentController
{
    private readonly ContextResolver _contextResolver;
    private readonly DecisionEngine _decisionEngine;
    private readonly CyclePlanner _cyclePlanner;
    private readonly PlanMergeService _planMergeService;

    public EnvironmentController()
        : this(
            new ContextResolver(),
            new DecisionEngine(),
            new CyclePlanner(),
            new PlanMergeService())
    {
    }

    public EnvironmentController(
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

    /// <summary>
    /// 执行一次完整的运行控制 Tick。
    /// 它既输出本拍对外可见的结果，也负责生成下一拍继续使用的 StateAfter。
    /// </summary>
    public EnvironmentControlTickResult Tick(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInputFrame input,
        EnvironmentControlState state,
        EnvironmentControlPlannerOptions? options = null)
    {
        options ??= new EnvironmentControlPlannerOptions();

        // 这里把“输入态”“规划态”“发布态”显式拆开，便于审阅时区分：
        // snapshot 是当前观测值；
        // planningState/currentPlan 是上一轮遗留的控制记忆；
        // publishedPlan/publishedCycles 是本轮最终对外生效的结果。
        var snapshot = input.ToSnapshot();
        var planningState = ToPlanningState(state);
        var currentPlan = ToPlan(state);
        var context = _contextResolver.Resolve(configuration, snapshot, options);
        var decision = _decisionEngine.Decide(configuration, snapshot, planningState, context);
        var nextRevision = Math.Max(state.CurrentPlanRevision, currentPlan?.PlanRevision ?? 0) + 1;
        var candidatePlan = _cyclePlanner.BuildCandidatePlan(configuration, snapshot, planningState, decision, options, nextRevision);
        var publishedPlan = _planMergeService.Merge(configuration, currentPlan, candidatePlan, input.Timestamp, options.FreezeLeadTime);
        var publishedCycles = publishedPlan.Cycles.Select(ToRuntimeCycle).ToList();
        var currentCycle = ResolveCurrentCycle(publishedCycles, input.Timestamp);
        var nextState = BuildNextState(state, input, decision, publishedPlan, publishedCycles, currentCycle);
        var events = EnvironmentControlEventBuilder.BuildEvents(
            state,
            nextState,
            publishedCycles,
            currentCycle,
            candidatePlan,
            publishedPlan,
            input.Timestamp,
            decision.TriggeredRules);

        return new EnvironmentControlTickResult
        {
            Timestamp = input.Timestamp,
            InputFrame = input,
            StateBefore = state,
            StateAfter = nextState,
            Context = context,
            DesiredMode = decision.DesiredMode,
            Mode = decision.Mode,
            Level = decision.TargetLevel,
            RequestedLevel = decision.RequestedLevel,
            ExecutionPhase = decision.ExecutionPhase,
            DemandAirVolume = decision.FinalDemandAirVolume,
            PlannedAirVolume = currentCycle?.PlannedAirVolume ?? publishedCycles.FirstOrDefault()?.PlannedAirVolume,
            CurrentCycle = currentCycle,
            PlannedCycles = publishedCycles,
            Commands = publishedPlan.Cycles.SelectMany(cycle => cycle.Commands).OrderBy(command => command.Timestamp).ToList(),
            Events = events,
            TriggeredRules = decision.TriggeredRules,
            Reason = decision.Reason
        };
    }

    /// <summary>
    /// 将运行态裁剪成决策/规划真正需要的状态子集。
    /// 这里不直接复用 EnvironmentControlState，
    /// 是为了把“对外展示/运行态字段”和“控制算法需要的记忆字段”分层。
    /// </summary>
    private static VentilationControlState ToPlanningState(EnvironmentControlState state) =>
        new()
        {
            PreviousFinalDemandAirVolume = state.PreviousFinalDemandAirVolume,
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
    /// 把上一轮已发布周期重新包装成规划态。
    /// 后续 PlanMergeService 会基于它判断哪些周期需要冻结保留。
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
            Cycles = state.PublishedCycles.Select(ToPlanningCycle).ToList()
        };
    }

    /// <summary>
    /// 把运行态周期重新投影回规划态周期。
    /// 这样 Merge 阶段可以继续在统一的规划模型上工作。
    /// </summary>
    private static VentilationCyclePlan ToPlanningCycle(EnvironmentControlCycle cycle) =>
        new()
        {
            CycleId = cycle.CycleId,
            CycleSequence = cycle.CycleSequence,
            PlanRevision = 0,
            StartTime = cycle.StartTime,
            EndTime = cycle.EndTime,
            IsFrozen = cycle.IsFrozen,
            Mode = cycle.Mode,
            Level = cycle.Level,
            TargetAirVolume = cycle.TargetAirVolume,
            PlannedAirVolume = cycle.PlannedAirVolume,
            VariableFanFrequency = cycle.VariableFanFrequency,
            FanOpenDurationSeconds = cycle.FanOpenDurationSeconds,
            AlternateRunCount = cycle.AlternateRunCount,
            AirInletOpeningPercent = cycle.AirInletOpeningPercent,
            WasAdjustedInCycle = cycle.WasAdjustedInCycle,
            OriginalFanOpenDurationSeconds = cycle.OriginalFanOpenDurationSeconds,
            OriginalEndTime = cycle.OriginalEndTime,
            InCycleAdjustmentSummary = cycle.InCycleAdjustmentSummary,
            Commands = cycle.Commands
        };

    /// <summary>
    /// 把规划态周期投影成运行态周期。
    /// 发布完成后，对外暴露和状态持久化都统一使用运行态表达。
    /// </summary>
    private static EnvironmentControlCycle ToRuntimeCycle(VentilationCyclePlan cycle) =>
        new()
        {
            CycleId = cycle.CycleId,
            CycleSequence = cycle.CycleSequence,
            StartTime = cycle.StartTime,
            EndTime = cycle.EndTime,
            IsFrozen = cycle.IsFrozen,
            Mode = cycle.Mode,
            Level = cycle.Level,
            TargetAirVolume = cycle.TargetAirVolume,
            PlannedAirVolume = cycle.PlannedAirVolume,
            VariableFanFrequency = cycle.VariableFanFrequency,
            FanOpenDurationSeconds = cycle.FanOpenDurationSeconds,
            AlternateRunCount = cycle.AlternateRunCount,
            AirInletOpeningPercent = cycle.AirInletOpeningPercent,
            WasAdjustedInCycle = cycle.WasAdjustedInCycle,
            OriginalFanOpenDurationSeconds = cycle.OriginalFanOpenDurationSeconds,
            OriginalEndTime = cycle.OriginalEndTime,
            InCycleAdjustmentSummary = cycle.InCycleAdjustmentSummary,
            Commands = cycle.Commands
        };

    /// <summary>
    /// 在已发布时间线上找到“当前所在周期”。
    /// 若当前时间尚未进入任何周期，则返回最先即将生效的那个周期。
    /// </summary>
    private static EnvironmentControlCycle? ResolveCurrentCycle(
        IReadOnlyList<EnvironmentControlCycle> cycles,
        DateTimeOffset timestamp) =>
        cycles.FirstOrDefault(cycle => cycle.StartTime <= timestamp && cycle.EndTime > timestamp)
        ?? cycles.FirstOrDefault(cycle => cycle.StartTime > timestamp);

    /// <summary>
    /// 把本轮决策结果沉淀回运行态。
    /// 注意这里记录的是“发布后当前周期”的时间与执行参数，而不是候选计划的原始结果。
    /// </summary>
    private static EnvironmentControlState BuildNextState(
        EnvironmentControlState previousState,
        EnvironmentControlInputFrame input,
        VentilationDecision decision,
        VentilationPlan publishedPlan,
        IReadOnlyList<EnvironmentControlCycle> publishedCycles,
        EnvironmentControlCycle? currentCycle)
    {
        return new EnvironmentControlState
        {
            CurrentMode = decision.Mode,
            CurrentLevel = decision.TargetLevel,
            CurrentExecutionPhase = decision.ExecutionPhase,
            CurrentCycleSequence = currentCycle?.CycleSequence ?? previousState.CurrentCycleSequence,
            CurrentCycleStartTime = currentCycle?.StartTime ?? previousState.CurrentCycleStartTime,
            CurrentCycleEndTime = currentCycle?.EndTime ?? previousState.CurrentCycleEndTime,
            FreezeLeadTime = publishedPlan.FreezeLeadTime,
            PreviousFinalDemandAirVolume = decision.FinalDemandAirVolume,
            PreviousIndoorAverageTemperature = input.IndoorAvgTemp ?? previousState.PreviousIndoorAverageTemperature,
            CurrentAirInletOpeningPercent = currentCycle?.AirInletOpeningPercent ?? previousState.CurrentAirInletOpeningPercent,
            CurrentVariableFanFrequency = currentCycle?.VariableFanFrequency ?? previousState.CurrentVariableFanFrequency,
            CurrentAlternateSlot = ResolveNextAlternateSlot(previousState.CurrentAlternateSlot, decision.ExecutionTarget),
            CurrentPlanRevision = publishedPlan.PlanRevision,
            LastModeOrLevelChangeTimestamp = HasModeOrLevelChanged(previousState, decision)
                ? currentCycle?.StartTime ?? previousState.CurrentCycleStartTime ?? DateTimeOffset.MinValue
                : previousState.LastModeOrLevelChangeTimestamp,
            LastAirVolumeChangeTimestamp = HasDemandChanged(previousState, decision.FinalDemandAirVolume)
                ? currentCycle?.StartTime ?? previousState.CurrentCycleStartTime ?? DateTimeOffset.MinValue
                : previousState.LastAirVolumeChangeTimestamp,
            MiniTrend = decision.MiniTrend,
            TranMiniAdjustmentTrend = decision.TranMiniAdjustmentTrend,
            LongitudinalAdjustmentTrend = decision.LongitudinalAdjustmentTrend,
            CrossModeTransition = decision.CrossModeTransition,
            PublishedCycles = publishedCycles,
            EquipmentStates = previousState.EquipmentStates
        };
    }

    /// <summary>
    /// 计算下一拍交替风机槽位。
    /// 只有过渡档位且存在交替运行风机时，槽位才会向前推进。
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

    /// <summary>
    /// 判断本拍是否发生模式或档位切换。
    /// </summary>
    private static bool HasModeOrLevelChanged(EnvironmentControlState previousState, VentilationDecision decision) =>
        previousState.CurrentMode != decision.Mode
        || !string.Equals(previousState.CurrentLevel, decision.TargetLevel, StringComparison.Ordinal);

    /// <summary>
    /// 判断本拍闭环需求风量是否发生变化。
    /// 使用一个较小阈值，避免浮点误差造成伪变化。
    /// </summary>
    private static bool HasDemandChanged(EnvironmentControlState previousState, double? nextDemand)
    {
        if (previousState.PreviousFinalDemandAirVolume is null || nextDemand is null)
        {
            return nextDemand is not null;
        }

        return Math.Abs(previousState.PreviousFinalDemandAirVolume.Value - nextDemand.Value) > 1;
    }
}
