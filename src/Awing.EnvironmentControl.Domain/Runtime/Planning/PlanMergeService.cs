using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Planning;

/// <summary>
/// 把“上一轮已发布计划”和“本轮候选计划”合并成新的发布计划。
/// 合并时需要同时满足冻结窗口约束、当前活动周期保留语义，以及未来周期连续重排语义。
/// </summary>
public sealed class PlanMergeService
{
    /// <summary>
    /// 将上一轮已发布计划与本轮候选计划合并成新的已发布计划。
    /// 结果保证时间线连续、无重叠，并且冻结窗口内的周期不会被候选计划覆盖。
    /// </summary>
    public VentilationPlan Merge(
        EnvironmentControlConfiguration configuration,
        VentilationPlan? currentPlan,
        VentilationPlan candidatePlan,
        DateTimeOffset now,
        TimeSpan freezeLeadTime)
    {
        var activeCycle = currentPlan?.Cycles
            .Where(cycle => cycle.StartTime <= now && cycle.EndTime > now)
            .OrderBy(cycle => cycle.StartTime)
            .FirstOrDefault();

        var preservedCycles = new List<VentilationCyclePlan>();
        if (activeCycle is not null)
        {
            preservedCycles.Add(AdjustActiveCycle(configuration, activeCycle, candidatePlan.Cycles.FirstOrDefault(), now));
        }

        var frozenCycles = currentPlan?.Cycles
            .Where(cycle => cycle.EndTime > now)
            .Where(cycle => cycle.StartTime - now <= freezeLeadTime)
            .Where(cycle => activeCycle is null || cycle.CycleId != activeCycle.CycleId)
            .OrderBy(cycle => cycle.StartTime)
            .ToList()
            ?? [];

        var mergeStartTime = preservedCycles.Count == 0 && frozenCycles.Count == 0
            ? now
            : preservedCycles.Select(cycle => cycle.EndTime)
                .Concat(frozenCycles.Select(cycle => cycle.EndTime))
                .Max();

        var replacementCycles = candidatePlan.Cycles
            .Where(cycle => cycle.EndTime > mergeStartTime)
            .OrderBy(cycle => cycle.StartTime)
            .ToList();

        var mergedCycles = new List<VentilationCyclePlan>(preservedCycles.Count + frozenCycles.Count + replacementCycles.Count);
        mergedCycles.AddRange(preservedCycles.Select(cycle => CloneCycle(cycle, cycle.CycleSequence, candidatePlan.PlanRevision, isFrozen: true)));
        mergedCycles.AddRange(frozenCycles.Select(cycle => CloneCycle(cycle, cycle.CycleSequence, candidatePlan.PlanRevision, isFrozen: true)));

        var nextSequence = mergedCycles.Count == 0
            ? 1
            : mergedCycles.Max(cycle => cycle.CycleSequence) + 1;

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
    /// 尝试对当前正在执行的周期做“周期内调整”。
    /// 只有在同模式、且当前周期仍具有可改写的固定风机开关结构时，才会修改开机时长或结束时间。
    /// </summary>
    private static VentilationCyclePlan AdjustActiveCycle(
        EnvironmentControlConfiguration configuration,
        VentilationCyclePlan activeCycle,
        VentilationCyclePlan? candidateCycle,
        DateTimeOffset now)
    {
        if (candidateCycle is null
            || activeCycle.Mode == VentilationMode.LongitudinalVentilation
            || candidateCycle.Mode != activeCycle.Mode)
        {
            return activeCycle;
        }

        var currentOpenDuration = Math.Max(activeCycle.FanOpenDurationSeconds, 0);
        if (currentOpenDuration <= 0)
        {
            return activeCycle;
        }

        var elapsedSeconds = Math.Max(0, (now - activeCycle.StartTime).TotalSeconds);
        var activePlannedAirVolume = activeCycle.PlannedAirVolume;
        var candidatePlannedAirVolume = candidateCycle.PlannedAirVolume;
        if (Math.Abs(candidatePlannedAirVolume - activePlannedAirVolume) < 1)
        {
            return activeCycle;
        }

        var currentCycleSeconds = Math.Max(1, (int)Math.Round((activeCycle.EndTime - activeCycle.StartTime).TotalSeconds, MidpointRounding.AwayFromZero));
        var minimumOpenDuration = ResolveMinimumOpenDuration(configuration, activeCycle);
        var minimumCloseDuration = Math.Max(configuration.Ventilation.Strategy.AirVolumeChangeLimit.FanUnitMinCloseTime, 0);
        var maxOpenDuration = Math.Max(currentCycleSeconds - minimumCloseDuration, 0);
        var isRunning = elapsedSeconds < currentOpenDuration;
        var desiredOpenDuration = ResolveDesiredOpenDuration(currentOpenDuration, activePlannedAirVolume, candidatePlannedAirVolume, maxOpenDuration);

        var adjustedOpenDuration = currentOpenDuration;
        var adjustedEndTime = activeCycle.EndTime;

        if (candidatePlannedAirVolume > activePlannedAirVolume)
        {
            if (isRunning)
            {
                var lowerBound = Math.Max(minimumOpenDuration, (int)Math.Ceiling(elapsedSeconds));
                adjustedOpenDuration = Math.Clamp(
                    desiredOpenDuration,
                    lowerBound,
                    Math.Max(lowerBound, maxOpenDuration));
            }
            else
            {
                var desiredCycleSeconds = ResolveDesiredCycleSeconds(currentCycleSeconds, activePlannedAirVolume, candidatePlannedAirVolume);
                var minimumCycleSeconds = currentOpenDuration + minimumCloseDuration;
                var adjustedCycleSeconds = Math.Clamp(desiredCycleSeconds, minimumCycleSeconds, currentCycleSeconds);
                adjustedEndTime = Max(now, activeCycle.StartTime.AddSeconds(adjustedCycleSeconds));
            }
        }
        else if (isRunning)
        {
            var lowerBound = elapsedSeconds >= minimumOpenDuration
                ? (int)Math.Ceiling(elapsedSeconds)
                : minimumOpenDuration;
            adjustedOpenDuration = Math.Clamp(
                desiredOpenDuration,
                lowerBound,
                Math.Max(lowerBound, maxOpenDuration));
        }

        if (adjustedOpenDuration == currentOpenDuration && adjustedEndTime == activeCycle.EndTime)
        {
            return activeCycle;
        }

        return new VentilationCyclePlan
        {
            CycleId = activeCycle.CycleId,
            CycleSequence = activeCycle.CycleSequence,
            PlanRevision = activeCycle.PlanRevision,
            StartTime = activeCycle.StartTime,
            EndTime = adjustedEndTime,
            IsFrozen = activeCycle.IsFrozen,
            Mode = activeCycle.Mode,
            Level = activeCycle.Level,
            TargetAirVolume = candidateCycle.TargetAirVolume,
            PlannedAirVolume = candidateCycle.PlannedAirVolume,
            VariableFanFrequency = activeCycle.VariableFanFrequency,
            FanOpenDurationSeconds = adjustedOpenDuration,
            AlternateRunCount = activeCycle.AlternateRunCount,
            AirInletOpeningPercent = activeCycle.AirInletOpeningPercent,
            WasAdjustedInCycle = true,
            OriginalFanOpenDurationSeconds = activeCycle.OriginalFanOpenDurationSeconds ?? activeCycle.FanOpenDurationSeconds,
            OriginalEndTime = activeCycle.OriginalEndTime ?? activeCycle.EndTime,
            InCycleAdjustmentSummary = BuildAdjustmentSummary(activeCycle, candidateCycle, adjustedOpenDuration, adjustedEndTime),
            Commands = RewriteFixedFanCommands(activeCycle, adjustedOpenDuration)
        };
    }

    /// <summary>
    /// 根据风量变化比例估算新的开机时长。
    /// 用于“风机仍在运行”时，通过拉长或缩短开机段来调整当前周期产能。
    /// </summary>
    private static int ResolveDesiredOpenDuration(
        int currentOpenDuration,
        double activePlannedAirVolume,
        double candidatePlannedAirVolume,
        int maxOpenDuration)
    {
        if (currentOpenDuration <= 0 || activePlannedAirVolume <= 0 || candidatePlannedAirVolume <= 0)
        {
            return currentOpenDuration;
        }

        var ratio = candidatePlannedAirVolume / activePlannedAirVolume;
        var desiredOpenDuration = (int)Math.Round(currentOpenDuration * ratio, MidpointRounding.AwayFromZero);
        return Math.Clamp(desiredOpenDuration, 0, Math.Max(maxOpenDuration, 0));
    }

    /// <summary>
    /// 反推一个更适合新需求风量的周期总时长。
    /// 用于“循环风机已经停止”时，通过提前结束当前周期来提升下一个周期的到来速度。
    /// </summary>
    private static int ResolveDesiredCycleSeconds(
        int currentCycleSeconds,
        double activePlannedAirVolume,
        double candidatePlannedAirVolume)
    {
        if (currentCycleSeconds <= 0 || activePlannedAirVolume <= 0 || candidatePlannedAirVolume <= 0)
        {
            return currentCycleSeconds;
        }

        var ratio = activePlannedAirVolume / candidatePlannedAirVolume;
        return (int)Math.Round(currentCycleSeconds * Math.Clamp(ratio, 0, 1), MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 生成周期内调整摘要文本。
    /// 文本面向 UI 和日志，直观说明本次调整改写了哪些关键字段。
    /// </summary>
    private static string BuildAdjustmentSummary(
        VentilationCyclePlan activeCycle,
        VentilationCyclePlan candidateCycle,
        int adjustedOpenDuration,
        DateTimeOffset adjustedEndTime)
    {
        var items = new List<string>();

        if (adjustedOpenDuration != activeCycle.FanOpenDurationSeconds)
        {
            items.Add($"开机 {activeCycle.FanOpenDurationSeconds}s -> {adjustedOpenDuration}s");
        }

        if (adjustedEndTime != activeCycle.EndTime)
        {
            items.Add($"周期结束 {activeCycle.EndTime:HH:mm:ss} -> {adjustedEndTime:HH:mm:ss}");
        }

        if (Math.Abs(candidateCycle.PlannedAirVolume - activeCycle.PlannedAirVolume) >= 1)
        {
            items.Add($"计划风量 {activeCycle.PlannedAirVolume:0.##} -> {candidateCycle.PlannedAirVolume:0.##}");
        }

        return items.Count == 0 ? "周期内调整" : string.Join(" | ", items);
    }

    /// <summary>
    /// 按新的开机时长重写固定风机关机命令。
    /// 这里只改写关机时间，不改变设备集合、开启命令或其它命令类型。
    /// </summary>
    private static IReadOnlyList<ControlCommand> RewriteFixedFanCommands(
        VentilationCyclePlan activeCycle,
        int adjustedOpenDurationSeconds)
    {
        var turnOffTime = activeCycle.StartTime.AddSeconds(Math.Max(adjustedOpenDurationSeconds, 0));

        return activeCycle.Commands
            .Select(command =>
            {
                if (command.EquipmentType != ControlledEquipmentType.FixedFanGroup
                    || command.CommandType != ControlCommandType.TurnOff)
                {
                    return command;
                }

                return new ControlCommand
                {
                    Timestamp = turnOffTime,
                    EquipmentType = command.EquipmentType,
                    EquipmentId = command.EquipmentId,
                    CommandType = command.CommandType,
                    Value = command.Value,
                    Unit = command.Unit,
                    Reason = command.Reason,
                    CycleId = command.CycleId,
                    CycleSequence = command.CycleSequence
                };
            })
            .OrderBy(command => command.Timestamp)
            .ThenBy(command => command.EquipmentType)
            .ThenBy(command => command.EquipmentId, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// 解析当前周期允许的最小开机时长。
    /// 过渡模式优先取当前档位的 MinOpenDuration，其余模式退回全局最小开机时间约束。
    /// </summary>
    private static int ResolveMinimumOpenDuration(
        EnvironmentControlConfiguration configuration,
        VentilationCyclePlan activeCycle)
    {
        if (activeCycle.Mode != VentilationMode.TransitionalVentilation)
        {
            return Math.Max(configuration.Ventilation.Strategy.AirVolumeChangeLimit.FanUnitMinOpenTime, 0);
        }

        return configuration.Ventilation.TransitionalLevels
            .FirstOrDefault(level => string.Equals(level.LevelName, activeCycle.Level, StringComparison.Ordinal))
            ?.MinOpenDuration
            ?? configuration.Ventilation.Strategy.AirVolumeChangeLimit.FanUnitMinOpenTime;
    }

    /// <summary>
    /// 返回两个时间中的较大值。
    /// 用于保证调整后的周期结束时间不会回退到当前时刻之前。
    /// </summary>
    private static DateTimeOffset Max(DateTimeOffset left, DateTimeOffset right) =>
        left >= right ? left : right;

    /// <summary>
    /// 克隆一个周期并挂到新的 plan revision 和 cycle sequence 下。
    /// 冻结保留周期虽然内容不变，但在对外视角上仍属于新的发布版本。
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
            WasAdjustedInCycle = cycle.WasAdjustedInCycle,
            OriginalFanOpenDurationSeconds = cycle.OriginalFanOpenDurationSeconds,
            OriginalEndTime = cycle.OriginalEndTime,
            InCycleAdjustmentSummary = cycle.InCycleAdjustmentSummary,
            Commands = remappedCommands
        };
    }

    /// <summary>
    /// 把候选周期整体平移到新的起点。
    /// 这里只平移时间轴，不改变模式、风量以及命令相对起点的偏移关系。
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
            WasAdjustedInCycle = cycle.WasAdjustedInCycle,
            OriginalFanOpenDurationSeconds = cycle.OriginalFanOpenDurationSeconds,
            OriginalEndTime = cycle.OriginalEndTime,
            InCycleAdjustmentSummary = cycle.InCycleAdjustmentSummary,
            Commands = rebasedCommands
        };
    }
}
