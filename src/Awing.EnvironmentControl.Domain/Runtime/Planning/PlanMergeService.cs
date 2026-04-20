using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Planning;

/// <summary>
/// 把“上一轮已发布计划”和“本轮候选计划”合并成新的发布计划。
/// 关键语义：
/// - 冻结窗口内的周期保留，不允许重规划覆盖；
/// - 冻结窗口后的周期整体由候选计划替换；
/// - 替换后的周期会从 mergeStartTime 起连续重排，保证发布时间线上无重叠无空洞。
/// </summary>
public sealed class PlanMergeService
{
    /// <summary>
    /// 把上一轮已发布计划与本轮候选计划合并成新的发布计划。
    /// 合并结果仍然保证时间线上连续、无重叠，并且冻结窗口内的周期不会被覆盖。
    /// </summary>
    public VentilationPlan Merge(
        VentilationPlan? currentPlan,
        VentilationPlan candidatePlan,
        DateTimeOffset now,
        TimeSpan freezeLeadTime)
    {
        // frozenCycles 是“已经临近执行、不能轻易再改”的已发布周期。
        var frozenCycles = currentPlan?.Cycles
            .Where(cycle => cycle.EndTime > now)
            .Where(cycle => cycle.StartTime - now <= freezeLeadTime)
            .OrderBy(cycle => cycle.StartTime)
            .ToList()
            ?? [];

        // mergeStartTime 表示从哪里开始允许替换。
        // 若没有冻结周期，则从当前时刻直接接上；
        // 若存在冻结周期，则只能从最后一个冻结周期结束后开始续写。
        var mergeStartTime = frozenCycles.Count == 0
            ? now
            : frozenCycles.Max(cycle => cycle.EndTime);

        var replacementCycles = candidatePlan.Cycles
            .Where(cycle => cycle.EndTime > mergeStartTime)
            .OrderBy(cycle => cycle.StartTime)
            .ToList();

        var mergedCycles = new List<VentilationCyclePlan>(frozenCycles.Count + replacementCycles.Count);
        mergedCycles.AddRange(frozenCycles.Select(cycle => CloneCycle(cycle, cycle.CycleSequence, candidatePlan.PlanRevision, isFrozen: true)));

        var nextSequence = frozenCycles.Count == 0
            ? 1
            : frozenCycles.Max(cycle => cycle.CycleSequence) + 1;

        foreach (var cycle in replacementCycles)
        {
            var adjustedCycle = RebaseCycle(cycle, mergeStartTime);
            mergedCycles.Add(CloneCycle(adjustedCycle, nextSequence, candidatePlan.PlanRevision, isFrozen: false));
            mergeStartTime = adjustedCycle.EndTime;
            nextSequence++;
        }

        return new VentilationPlan
        {
            PlanRevision = candidatePlan.PlanRevision,
            GeneratedAt = candidatePlan.GeneratedAt,
            FreezeLeadTime = freezeLeadTime,
            Cycles = mergedCycles
        };
    }

    /// <summary>
    /// 冻结保留的周期仍会挂到新的 plan revision 下，
    /// 这样外部看到的是“一个新的发布版本”，但周期内容保持不变。
    /// </summary>
    private static VentilationCyclePlan CloneCycle(
        VentilationCyclePlan cycle,
        int cycleSequence,
        int planRevision,
        bool isFrozen)
    {
        var remappedCommands = cycle.Commands
            .Select(command => new ControlCommand
            {
                Timestamp = command.Timestamp,
                EquipmentType = command.EquipmentType,
                EquipmentId = command.EquipmentId,
                CommandType = command.CommandType,
                Value = command.Value,
                Unit = command.Unit,
                Reason = command.Reason,
                CycleId = cycle.CycleId,
                CycleSequence = cycleSequence
            })
            .ToList();

        return new VentilationCyclePlan
        {
            CycleId = cycle.CycleId,
            CycleSequence = cycleSequence,
            PlanRevision = planRevision,
            StartTime = cycle.StartTime,
            EndTime = cycle.EndTime,
            IsFrozen = isFrozen,
            Mode = cycle.Mode,
            Level = cycle.Level,
            TargetAirVolume = cycle.TargetAirVolume,
            PlannedAirVolume = cycle.PlannedAirVolume,
            VariableFanFrequency = cycle.VariableFanFrequency,
            FanOpenDurationSeconds = cycle.FanOpenDurationSeconds,
            AlternateRunCount = cycle.AlternateRunCount,
            AirInletOpeningPercent = cycle.AirInletOpeningPercent,
            Commands = remappedCommands
        };
    }

    /// <summary>
    /// 把候选周期平移到新的起点。
    /// 注意这里只平移时间轴，不改模式、风量和命令相对偏移。
    /// </summary>
    private static VentilationCyclePlan RebaseCycle(VentilationCyclePlan cycle, DateTimeOffset newStartTime)
    {
        var originalStart = cycle.StartTime;
        var duration = cycle.EndTime - cycle.StartTime;
        var rebasedCommands = cycle.Commands
            .Select(command => new ControlCommand
            {
                Timestamp = newStartTime + (command.Timestamp - originalStart),
                EquipmentType = command.EquipmentType,
                EquipmentId = command.EquipmentId,
                CommandType = command.CommandType,
                Value = command.Value,
                Unit = command.Unit,
                Reason = command.Reason,
                CycleId = cycle.CycleId,
                CycleSequence = cycle.CycleSequence
            })
            .ToList();

        return new VentilationCyclePlan
        {
            CycleId = cycle.CycleId,
            CycleSequence = cycle.CycleSequence,
            PlanRevision = cycle.PlanRevision,
            StartTime = newStartTime,
            EndTime = newStartTime + duration,
            IsFrozen = cycle.IsFrozen,
            Mode = cycle.Mode,
            Level = cycle.Level,
            TargetAirVolume = cycle.TargetAirVolume,
            PlannedAirVolume = cycle.PlannedAirVolume,
            VariableFanFrequency = cycle.VariableFanFrequency,
            FanOpenDurationSeconds = cycle.FanOpenDurationSeconds,
            AlternateRunCount = cycle.AlternateRunCount,
            AirInletOpeningPercent = cycle.AirInletOpeningPercent,
            Commands = rebasedCommands
        };
    }
}
