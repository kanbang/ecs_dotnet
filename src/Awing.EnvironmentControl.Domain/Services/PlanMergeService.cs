using Awing.EnvironmentControl.Domain.Models;

namespace Awing.EnvironmentControl.Domain.Services;

public sealed class PlanMergeService
{
    public VentilationPlan Merge(
        VentilationPlan? currentPlan,
        VentilationPlan candidatePlan,
        DateTimeOffset now,
        TimeSpan freezeLeadTime)
    {
        var frozenCycles = currentPlan?.Cycles
            .Where(cycle => cycle.EndTime > now)
            .Where(cycle => cycle.StartTime - now <= freezeLeadTime)
            .OrderBy(cycle => cycle.StartTime)
            .ToList()
            ?? [];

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
