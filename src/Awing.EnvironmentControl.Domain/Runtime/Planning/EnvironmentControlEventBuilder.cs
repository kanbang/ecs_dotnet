using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Planning;
/// <summary>
/// 把本拍控制结果翻译成“可审阅事件流”。
/// 这些事件不参与控制闭环，只服务于日志、可视化和新旧引擎对照解释。
/// </summary>
public static class EnvironmentControlEventBuilder
{
    /// <summary>
    /// 根据前后状态差异、已发布周期和本拍命令生成事件列表。
    /// </summary>
    public static IReadOnlyList<EnvironmentControlEvent> BuildEvents(
        EnvironmentControlState previousState,
        EnvironmentControlState nextState,
        IReadOnlyList<EnvironmentControlCycle> publishedCycles,
        EnvironmentControlCycle? currentCycle,
        VentilationPlan candidatePlan,
        VentilationPlan publishedPlan,
        DateTimeOffset timestamp,
        IReadOnlyList<string>? triggeredRules = null)
    {
        var events = new List<EnvironmentControlEvent>();

        if (previousState.CurrentMode != nextState.CurrentMode && nextState.CurrentMode is not null)
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.ModeChanged, $"模式切换至 {nextState.CurrentMode}"));
        }

        if (!string.Equals(previousState.CurrentLevel, nextState.CurrentLevel, StringComparison.Ordinal) && nextState.CurrentLevel is not null)
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.LevelChanged, $"档位切换至 {nextState.CurrentLevel}"));
        }

        if (previousState.CurrentExecutionPhase != nextState.CurrentExecutionPhase)
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.ExecutionPhaseChanged, $"执行阶段 {nextState.CurrentExecutionPhase}"));
        }

        if (triggeredRules is not null)
        {
            AppendRuleEvents(events, triggeredRules, timestamp);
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

    /// <summary>
    /// 把触发规则映射成更粗粒度、可展示的业务事件。
    /// </summary>
    private static void AppendRuleEvents(
        ICollection<EnvironmentControlEvent> events,
        IReadOnlyList<string> triggeredRules,
        DateTimeOffset timestamp)
    {
        if (triggeredRules.Any(IsGasRule))
        {
            var rules = string.Join(", ", triggeredRules.Where(IsGasRule).Distinct(StringComparer.Ordinal));
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.GasCorrectionTriggered, $"气体修正触发: {rules}"));
        }

        if (triggeredRules.Any(rule => string.Equals(rule, "Dehumidification", StringComparison.Ordinal)))
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.DehumidificationTriggered, "除湿修正触发"));
        }
    }

    private static bool IsGasRule(string rule) =>
        string.Equals(rule, "CO2High", StringComparison.Ordinal)
        || string.Equals(rule, "CO2Low", StringComparison.Ordinal)
        || string.Equals(rule, "NH3High", StringComparison.Ordinal);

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
}
