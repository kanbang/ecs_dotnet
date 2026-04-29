using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Execution;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Planning;

/// <summary>
/// 把“上一轮已发布计划”和“本轮候选计划”裁决成新的发布时间轴。
/// 设计目标是把活动周期调整、冻结周期保留和未来周期替换拆开处理，
/// 同时保证时间轴连续、无重叠，并把活动周期的最终实际执行结果显式输出。
/// </summary>
public sealed class PlanMergeService
{
    /// <summary>
    /// 合并当前计划和候选计划。
    /// 规则为：
    /// 1. 先识别活动周期、冻结未来周期和可替换未来周期；
    /// 2. 再裁决活动周期是否允许做周期内调整；
    /// 3. 最后重建一条连续、无空隙的发布时间轴。
    /// </summary>
    public VentilationPlanMergeResult Merge(
        EnvironmentControlConfiguration configuration,
        VentilationPlan? currentPlan,
        VentilationPlan candidatePlan,
        DateTimeOffset now,
        TimeSpan freezeLeadTime,
        ControlCommandExecutionSnapshot? executionSnapshot = null)
    {
        executionSnapshot ??= ControlCommandExecutionSnapshot.Empty;
        var partition = PartitionPlan(currentPlan, now, freezeLeadTime);
        var candidateCycle = candidatePlan.Cycles.OrderBy(cycle => cycle.StartTime).FirstOrDefault();
        var activeResult = partition.ActiveCycle is null
            ? CreateKeepResult(null, "NoActiveCycle")
            : ApplyActiveCycleAdjustment(configuration, partition.ActiveCycle, candidateCycle, now, executionSnapshot);
        var publishedPlan = RebuildPublishedPlan(currentPlan, partition, activeResult, candidatePlan, now, freezeLeadTime);

        ValidatePublishedPlan(publishedPlan);

        return new VentilationPlanMergeResult
        {
            PublishedPlan = publishedPlan,
            ActiveCycleResult = activeResult
        };
    }

    private static PlanPartition PartitionPlan(
        VentilationPlan? currentPlan,
        DateTimeOffset now,
        TimeSpan freezeLeadTime)
    {
        var orderedCurrentCycles = currentPlan?.Cycles
            .OrderBy(cycle => cycle.StartTime)
            .ToList()
            ?? [];

        var activeCycle = orderedCurrentCycles
            .FirstOrDefault(cycle => cycle.StartTime <= now && cycle.EndTime > now);

        var frozenFutureCycles = orderedCurrentCycles
            .Where(cycle => cycle.EndTime > now)
            .Where(cycle => activeCycle is null || cycle.CycleId != activeCycle.CycleId)
            .Where(cycle => cycle.StartTime - now <= freezeLeadTime)
            .ToList();

        var replaceableFutureCycles = orderedCurrentCycles
            .Where(cycle => cycle.EndTime > now)
            .Where(cycle => activeCycle is null || cycle.CycleId != activeCycle.CycleId)
            .Where(cycle => cycle.StartTime - now > freezeLeadTime)
            .ToList();

        return new PlanPartition(activeCycle, frozenFutureCycles, replaceableFutureCycles);
    }

    private static ActiveCycleAdjustmentResult ApplyActiveCycleAdjustment(
        EnvironmentControlConfiguration configuration,
        VentilationCyclePlan activeCycle,
        VentilationCyclePlan? candidateCycle,
        DateTimeOffset now,
        ControlCommandExecutionSnapshot executionSnapshot)
    {
        if (candidateCycle is null)
        {
            return CreateKeepResult(activeCycle, "NoCandidateCycle");
        }

        if (activeCycle.Mode == VentilationMode.LongitudinalVentilation)
        {
            return CreateKeepResult(activeCycle, "LongitudinalCycleIsNotAdjustable");
        }

        if (candidateCycle.Mode != activeCycle.Mode)
        {
            return CreateKeepResult(activeCycle, "ModeChanged");
        }

        var currentOpenDuration = Math.Max(activeCycle.FanOpenDurationSeconds, 0);
        if (currentOpenDuration <= 0)
        {
            return CreateKeepResult(activeCycle, "NoOpenDuration");
        }

        var activePlannedAirVolume = Math.Max(activeCycle.PlannedAirVolume, 0);
        var candidatePlannedAirVolume = Math.Max(candidateCycle.PlannedAirVolume, 0);
        if (Math.Abs(candidatePlannedAirVolume - activePlannedAirVolume) < 1)
        {
            return CreateKeepResult(activeCycle, "DemandDifferenceTooSmall");
        }

        var currentCycleSeconds = Math.Max(1, (int)Math.Round((activeCycle.EndTime - activeCycle.StartTime).TotalSeconds, MidpointRounding.AwayFromZero));
        var elapsedSeconds = Math.Clamp((int)Math.Ceiling((now - activeCycle.StartTime).TotalSeconds), 0, currentCycleSeconds);
        var minimumOpenDuration = ResolveMinimumOpenDuration(configuration, activeCycle);
        var minimumCloseDuration = Math.Max(configuration.Ventilation.Strategy.AirVolumeChangeLimit.FanUnitMinCloseTime, 0);
        var maxOpenDuration = Math.Max(currentCycleSeconds - minimumCloseDuration, 0);
        var isRunning = elapsedSeconds < currentOpenDuration;

        var adjustedOpenDuration = currentOpenDuration;
        var adjustedCycleSeconds = currentCycleSeconds;
        var action = "Keep";
        var reason = "NoAdjustmentNeeded";

        if (candidatePlannedAirVolume > activePlannedAirVolume)
        {
            if (isRunning)
            {
                if (!CanRewriteTurnOffCommands(activeCycle, executionSnapshot))
                {
                    return CreateKeepResult(activeCycle, "TurnOffCommandAlreadyDispatched");
                }

                var desiredOpenDuration = ResolveDesiredOpenDuration(currentOpenDuration, activePlannedAirVolume, candidatePlannedAirVolume, maxOpenDuration);
                var lowerBound = Math.Max(minimumOpenDuration, elapsedSeconds);
                adjustedOpenDuration = Math.Clamp(desiredOpenDuration, lowerBound, Math.Max(lowerBound, maxOpenDuration));
                action = adjustedOpenDuration != currentOpenDuration ? "ExtendOpenDuration" : "Keep";
                reason = adjustedOpenDuration != currentOpenDuration ? "DemandUpWhileRunning" : "OpenDurationAlreadyAtLimit";
            }
            else
            {
                var desiredCycleSeconds = ResolveDesiredCycleSeconds(currentCycleSeconds, activePlannedAirVolume, candidatePlannedAirVolume);
                var minimumCycleSeconds = currentOpenDuration + minimumCloseDuration;
                adjustedCycleSeconds = Math.Clamp(desiredCycleSeconds, minimumCycleSeconds, currentCycleSeconds);
                action = adjustedCycleSeconds != currentCycleSeconds ? "ShortenCycle" : "Keep";
                reason = adjustedCycleSeconds != currentCycleSeconds ? "DemandUpAfterFansStopped" : "CycleDurationAlreadyAtLimit";
            }
        }
        else if (isRunning)
        {
            if (!CanRewriteTurnOffCommands(activeCycle, executionSnapshot))
            {
                return CreateKeepResult(activeCycle, "TurnOffCommandAlreadyDispatched");
            }

            var desiredOpenDuration = ResolveDesiredOpenDuration(currentOpenDuration, activePlannedAirVolume, candidatePlannedAirVolume, maxOpenDuration);
            var lowerBound = elapsedSeconds >= minimumOpenDuration
                ? elapsedSeconds
                : minimumOpenDuration;
            adjustedOpenDuration = Math.Clamp(desiredOpenDuration, lowerBound, Math.Max(lowerBound, maxOpenDuration));
            action = adjustedOpenDuration != currentOpenDuration ? "ShortenOpenDuration" : "Keep";
            reason = adjustedOpenDuration != currentOpenDuration ? "DemandDownWhileRunning" : "OpenDurationAlreadyAtLimit";
        }
        else
        {
            reason = "DemandDownAfterFansStopped";
        }

        if (action == "Keep")
        {
            return CreateKeepResult(activeCycle, reason);
        }

        var adjustedEndTime = action == "ShortenCycle"
            ? Max(now, activeCycle.StartTime.AddSeconds(adjustedCycleSeconds))
            : activeCycle.EndTime;
        var effectivePlannedAirVolume = ResolveEffectivePlannedAirVolume(
            activePlannedAirVolume,
            currentOpenDuration,
            adjustedOpenDuration,
            currentCycleSeconds,
            adjustedCycleSeconds);

        var finalCycle = new VentilationCyclePlan
        {
            CycleId = activeCycle.CycleId,
            CycleSequence = activeCycle.CycleSequence,
            PlanRevision = activeCycle.PlanRevision,
            StartTime = activeCycle.StartTime,
            EndTime = adjustedEndTime,
            IsFrozen = activeCycle.IsFrozen,
            Mode = activeCycle.Mode,
            Level = activeCycle.Level,
            TargetAirVolume = effectivePlannedAirVolume,
            PlannedAirVolume = effectivePlannedAirVolume,
            VariableFanFrequency = activeCycle.VariableFanFrequency,
            FanOpenDurationSeconds = adjustedOpenDuration,
            AlternateRunCount = activeCycle.AlternateRunCount,
            AirInletOpeningPercent = activeCycle.AirInletOpeningPercent,
            WasAdjustedInCycle = true,
            OriginalFanOpenDurationSeconds = activeCycle.OriginalFanOpenDurationSeconds ?? activeCycle.FanOpenDurationSeconds,
            OriginalEndTime = activeCycle.OriginalEndTime ?? activeCycle.EndTime,
            InCycleAdjustmentSummary = BuildAdjustmentSummary(activeCycle, adjustedOpenDuration, adjustedEndTime, effectivePlannedAirVolume),
            Commands = RewriteFixedFanCommands(activeCycle, adjustedOpenDuration)
        };

        return new ActiveCycleAdjustmentResult
        {
            WasAdjusted = true,
            Action = action,
            Reason = reason,
            FinalCycle = finalCycle,
            EffectivePlannedAirVolume = effectivePlannedAirVolume,
            EffectiveFanOpenDurationSeconds = adjustedOpenDuration,
            EffectiveEndTime = adjustedEndTime
        };
    }

    private static VentilationPlan RebuildPublishedPlan(
        VentilationPlan? currentPlan,
        PlanPartition partition,
        ActiveCycleAdjustmentResult activeResult,
        VentilationPlan candidatePlan,
        DateTimeOffset now,
        TimeSpan freezeLeadTime)
    {
        var mergedCycles = new List<VentilationCyclePlan>();
        var cursor = now;

        if (partition.ActiveCycle is not null)
        {
            var activeCycle = activeResult.FinalCycle ?? partition.ActiveCycle;
            var rebasedActiveCycle = CloneCycle(activeCycle, activeCycle.CycleSequence, candidatePlan.PlanRevision, isFrozen: true);
            mergedCycles.Add(rebasedActiveCycle);
            cursor = rebasedActiveCycle.EndTime;
        }

        foreach (var frozenCycle in partition.FrozenFutureCycles.OrderBy(cycle => cycle.StartTime))
        {
            var rebasedFrozenCycle = RebaseCycle(frozenCycle, cursor);
            mergedCycles.Add(CloneCycle(rebasedFrozenCycle, frozenCycle.CycleSequence, candidatePlan.PlanRevision, isFrozen: true));
            cursor = rebasedFrozenCycle.EndTime;
        }

        var nextSequence = ResolveReplacementSequenceStart(currentPlan, partition, mergedCycles);
        foreach (var replacementCycle in ResolveReplacementCycles(candidatePlan, cursor))
        {
            var rebasedReplacementCycle = RebaseCycle(replacementCycle, cursor);
            mergedCycles.Add(CloneCycle(rebasedReplacementCycle, nextSequence, candidatePlan.PlanRevision, isFrozen: false));
            cursor = rebasedReplacementCycle.EndTime;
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

    private static int ResolveReplacementSequenceStart(
        VentilationPlan? currentPlan,
        PlanPartition partition,
        IReadOnlyList<VentilationCyclePlan> mergedCycles)
    {
        if (mergedCycles.Count > 0)
        {
            return mergedCycles.Max(cycle => cycle.CycleSequence) + 1;
        }

        if (partition.ReplaceableFutureCycles.Count > 0)
        {
            return partition.ReplaceableFutureCycles.Min(cycle => cycle.CycleSequence);
        }

        if (currentPlan?.Cycles.Count > 0)
        {
            return currentPlan.Cycles.Max(cycle => cycle.CycleSequence) + 1;
        }

        return 1;
    }

    private static IReadOnlyList<VentilationCyclePlan> ResolveReplacementCycles(VentilationPlan candidatePlan, DateTimeOffset cursor)
    {
        var candidateCycles = candidatePlan.Cycles
            .OrderBy(cycle => cycle.StartTime)
            .ToList();

        var replacementCycles = new List<VentilationCyclePlan>();
        foreach (var candidateCycle in candidateCycles)
        {
            if (replacementCycles.Count == 0 && candidateCycle.EndTime <= cursor)
            {
                continue;
            }

            replacementCycles.Add(candidateCycle);
        }

        return replacementCycles;
    }

    private static void ValidatePublishedPlan(VentilationPlan plan)
    {
        var orderedCycles = plan.Cycles.OrderBy(cycle => cycle.StartTime).ToList();
        for (var index = 0; index < orderedCycles.Count; index++)
        {
            var cycle = orderedCycles[index];
            if (cycle.EndTime <= cycle.StartTime)
            {
                throw new InvalidOperationException($"Cycle {cycle.CycleSequence} has non-positive duration.");
            }

            if (index > 0 && orderedCycles[index - 1].EndTime != cycle.StartTime)
            {
                throw new InvalidOperationException($"Cycle timeline is not continuous between sequence {orderedCycles[index - 1].CycleSequence} and {cycle.CycleSequence}.");
            }

            foreach (var command in cycle.Commands)
            {
                if (command.Timestamp < cycle.StartTime || command.Timestamp > cycle.EndTime)
                {
                    throw new InvalidOperationException($"Command {command.EquipmentId} in cycle {cycle.CycleSequence} is outside cycle bounds.");
                }
            }
        }
    }

    private static ActiveCycleAdjustmentResult CreateKeepResult(VentilationCyclePlan? activeCycle, string reason) =>
        new()
        {
            WasAdjusted = false,
            Action = "Keep",
            Reason = reason,
            FinalCycle = activeCycle,
            EffectivePlannedAirVolume = activeCycle?.PlannedAirVolume,
            EffectiveFanOpenDurationSeconds = activeCycle?.FanOpenDurationSeconds,
            EffectiveEndTime = activeCycle?.EndTime
        };

    private static bool CanRewriteTurnOffCommands(
        VentilationCyclePlan cycle,
        ControlCommandExecutionSnapshot executionSnapshot)
    {
        var turnOffCommands = cycle.Commands
            .Where(command => command.EquipmentType == ControlledEquipmentType.FixedFanGroup
                && command.CommandType == ControlCommandType.TurnOff)
            .ToList();
        if (turnOffCommands.Count == 0)
        {
            return false;
        }

        var stateByKey = executionSnapshot.Commands.ToDictionary(item => item.CommandKey, StringComparer.Ordinal);
        foreach (var command in turnOffCommands)
        {
            var key = ControlCommandKeyBuilder.BuildCommandKey(command);
            if (!stateByKey.TryGetValue(key, out var scheduled))
            {
                return false;
            }

            if (scheduled.State != ControlCommandLifecycleState.Planned)
            {
                return false;
            }
        }

        return true;
    }

    private static double ResolveEffectivePlannedAirVolume(
        double activePlannedAirVolume,
        int originalOpenDuration,
        int adjustedOpenDuration,
        int originalCycleSeconds,
        int adjustedCycleSeconds)
    {
        if (activePlannedAirVolume <= 0)
        {
            return 0;
        }

        var openRatio = originalOpenDuration <= 0 ? 1 : adjustedOpenDuration / (double)originalOpenDuration;
        var cycleRatio = adjustedCycleSeconds <= 0 ? 1 : originalCycleSeconds / (double)adjustedCycleSeconds;
        return activePlannedAirVolume * openRatio * cycleRatio;
    }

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

    private static string BuildAdjustmentSummary(
        VentilationCyclePlan activeCycle,
        int adjustedOpenDuration,
        DateTimeOffset adjustedEndTime,
        double effectivePlannedAirVolume)
    {
        var items = new List<string>();

        if (adjustedOpenDuration != activeCycle.FanOpenDurationSeconds)
        {
            items.Add($"Open {activeCycle.FanOpenDurationSeconds}s -> {adjustedOpenDuration}s");
        }

        if (adjustedEndTime != activeCycle.EndTime)
        {
            items.Add($"End {activeCycle.EndTime:HH:mm:ss} -> {adjustedEndTime:HH:mm:ss}");
        }

        if (Math.Abs(effectivePlannedAirVolume - activeCycle.PlannedAirVolume) >= 1)
        {
            items.Add($"AirVolume {activeCycle.PlannedAirVolume:0.##} -> {effectivePlannedAirVolume:0.##}");
        }

        return items.Count == 0 ? "In-cycle adjustment" : string.Join(" | ", items);
    }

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

                return CopyCommand(command, timestamp: turnOffTime);
            })
            .OrderBy(command => command.Timestamp)
            .ThenBy(command => command.EquipmentType)
            .ThenBy(command => command.EquipmentId, StringComparer.Ordinal)
            .ToList();
    }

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

    private static DateTimeOffset Max(DateTimeOffset left, DateTimeOffset right) =>
        left >= right ? left : right;

    private static ControlCommand CopyCommand(
        ControlCommand command,
        DateTimeOffset? timestamp = null,
        Guid? cycleId = null,
        int? cycleSequence = null) =>
        new()
        {
            Timestamp = timestamp ?? command.Timestamp,
            EquipmentType = command.EquipmentType,
            EquipmentId = command.EquipmentId,
            CommandType = command.CommandType,
            Value = command.Value,
            Unit = command.Unit,
            Reason = command.Reason,
            CycleId = cycleId ?? command.CycleId,
            CycleSequence = cycleSequence ?? command.CycleSequence
        };

    private static IReadOnlyList<ControlCommand> CopyCommandsForCycle(
        IReadOnlyList<ControlCommand> commands,
        Guid cycleId,
        int cycleSequence,
        DateTimeOffset? sourceStartTime = null,
        DateTimeOffset? targetStartTime = null) =>
        commands
            .Select(command => CopyCommand(
                command,
                timestamp: sourceStartTime is not null && targetStartTime is not null
                    ? targetStartTime.Value + (command.Timestamp - sourceStartTime.Value)
                    : command.Timestamp,
                cycleId: cycleId,
                cycleSequence: cycleSequence))
            .ToList();

    private static VentilationCyclePlan CloneCycle(
        VentilationCyclePlan cycle,
        int cycleSequence,
        int planRevision,
        bool isFrozen)
    {
        var remappedCommands = CopyCommandsForCycle(cycle.Commands, cycle.CycleId, cycleSequence);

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

    private static VentilationCyclePlan RebaseCycle(VentilationCyclePlan cycle, DateTimeOffset newStartTime)
    {
        var duration = cycle.EndTime - cycle.StartTime;
        var rebasedCommands = CopyCommandsForCycle(
            cycle.Commands,
            cycle.CycleId,
            cycle.CycleSequence,
            sourceStartTime: cycle.StartTime,
            targetStartTime: newStartTime);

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

    private sealed record PlanPartition(
        VentilationCyclePlan? ActiveCycle,
        IReadOnlyList<VentilationCyclePlan> FrozenFutureCycles,
        IReadOnlyList<VentilationCyclePlan> ReplaceableFutureCycles);
}
