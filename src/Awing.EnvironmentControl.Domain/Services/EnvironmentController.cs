using Awing.EnvironmentControl.Domain.Models;

namespace Awing.EnvironmentControl.Domain.Services;

/// <summary>
/// Domain 主入口。
/// 职责是把一次 Tick 串成完整流水线：
/// 1. 把输入帧转换成快照；
/// 2. 结合上一 Tick 状态做上下文解析与决策；
/// 3. 生成候选规划，并与当前已发布规划做冻结/替换合并；
/// 4. 产出新的运行态、当前周期、事件与命令集合。
/// </summary>
public interface IEnvironmentController
{
    EnvironmentControlTickResult Tick(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInputFrame input,
        EnvironmentControlState state,
        EnvironmentControlPlannerOptions? options = null);
}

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
        var publishedPlan = _planMergeService.Merge(currentPlan, candidatePlan, input.Timestamp, options.FreezeLeadTime);
        var publishedCycles = publishedPlan.Cycles.Select(ToRuntimeCycle).ToList();
        var currentCycle = ResolveCurrentCycle(publishedCycles, input.Timestamp);
        var nextState = BuildNextState(state, input, decision, publishedPlan, publishedCycles, currentCycle);
        var events = BuildEvents(state, nextState, publishedCycles, currentCycle, candidatePlan, publishedPlan, input.Timestamp);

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
            Commands = cycle.Commands
        };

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
            Commands = cycle.Commands
        };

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

    private static int ResolveNextAlternateSlot(int currentAlternateSlot, VentilationExecutionTarget target)
    {
        var alternateFanCount = target.TransitionalLevel?.FanUnitList.Count(fan => fan.OperationMode == FanOperationMode.Alternately) ?? 0;
        if (alternateFanCount == 0 || target.AlternateRunCount <= 0)
        {
            return currentAlternateSlot;
        }

        return (currentAlternateSlot + target.AlternateRunCount) % alternateFanCount;
    }

    private static bool HasModeOrLevelChanged(EnvironmentControlState previousState, VentilationDecision decision) =>
        previousState.CurrentMode != decision.Mode
        || !string.Equals(previousState.CurrentLevel, decision.TargetLevel, StringComparison.Ordinal);

    private static bool HasDemandChanged(EnvironmentControlState previousState, double? nextDemand)
    {
        if (previousState.PreviousFinalDemandAirVolume is null || nextDemand is null)
        {
            return nextDemand is not null;
        }

        return Math.Abs(previousState.PreviousFinalDemandAirVolume.Value - nextDemand.Value) > 1;
    }

    /// <summary>
    /// 事件流主要面向审阅与可视化，不参与控制闭环。
    /// 这里会同时记录模式/档位变化、冻结周期、重规划保留，以及当前周期内已排程命令。
    /// </summary>
    private static IReadOnlyList<EnvironmentControlEvent> BuildEvents(
        EnvironmentControlState previousState,
        EnvironmentControlState nextState,
        IReadOnlyList<EnvironmentControlCycle> publishedCycles,
        EnvironmentControlCycle? currentCycle,
        VentilationPlan candidatePlan,
        VentilationPlan publishedPlan,
        DateTimeOffset timestamp)
    {
        var events = new List<EnvironmentControlEvent>();

        if (previousState.CurrentMode != nextState.CurrentMode && nextState.CurrentMode is not null)
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.ModeChanged, $"模式切换为 {nextState.CurrentMode}"));
        }

        if (!string.Equals(previousState.CurrentLevel, nextState.CurrentLevel, StringComparison.Ordinal) && nextState.CurrentLevel is not null)
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.LevelChanged, $"档位切换为 {nextState.CurrentLevel}"));
        }

        if (previousState.CurrentExecutionPhase != nextState.CurrentExecutionPhase)
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.ExecutionPhaseChanged, $"执行阶段 {nextState.CurrentExecutionPhase}"));
        }

        foreach (var cycle in publishedCycles.Where(cycle => cycle.IsFrozen))
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.CycleFrozen, $"周期 {cycle.CycleSequence} 已冻结", cycle));
        }

        foreach (var cycle in publishedPlan.Cycles.Where(published => candidatePlan.Cycles.All(candidate => candidate.CycleId != published.CycleId)))
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.CycleReplanned, $"周期 {cycle.CycleSequence} 来自冻结保留", ToRuntimeCycle(cycle)));
        }

        if (currentCycle is not null)
        {
            events.AddRange(
                publishedPlan.Cycles
                    .Where(cycle => cycle.CycleId == currentCycle.CycleId)
                    .SelectMany(cycle => cycle.Commands)
                    .Select(command => new EnvironmentControlEvent
                    {
                        Timestamp = command.Timestamp,
                        Type = command.EquipmentType == ControlledEquipmentType.AirInlet
                            ? EnvironmentControlEventType.AirInletActionScheduled
                            : EnvironmentControlEventType.FanActionScheduled,
                        Label = $"{command.EquipmentId} {command.CommandType}",
                        Details = command.Reason,
                        CycleId = command.CycleId,
                        CycleSequence = command.CycleSequence
                    }));
        }

        return events
            .OrderBy(item => item.Timestamp)
            .ThenBy(item => item.Type)
            .ToList();
    }

    private static EnvironmentControlEvent CreateEvent(
        DateTimeOffset timestamp,
        EnvironmentControlEventType type,
        string label,
        EnvironmentControlCycle? cycle = null) =>
        new()
        {
            Timestamp = timestamp,
            Type = type,
            Label = label,
            CycleId = cycle?.CycleId,
            CycleSequence = cycle?.CycleSequence
        };
}
