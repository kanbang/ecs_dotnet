using Awing.EnvironmentControl.Domain.Models;

namespace Awing.EnvironmentControl.Domain.Services;

public sealed class CyclePlanner
{
    public VentilationPlan BuildCandidatePlan(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        VentilationDecision decision,
        EnvironmentControlPlannerOptions options,
        int planRevision)
    {
        var cycles = new List<VentilationCyclePlan>(options.PlanningCycleCount);
        var startTime = snapshot.Timestamp;
        var currentAirInletOpening = currentState.CurrentAirInletOpening;
        var currentVariableFrequency = currentState.CurrentVariableFanFrequency;
        var currentAlternateSlot = currentState.CurrentAlternateSlot;

        for (var index = 0; index < options.PlanningCycleCount; index++)
        {
            var cycleStart = startTime;
            var cycleEnd = cycleStart.AddSeconds(decision.ExecutionTarget.CycleTimeSeconds);
            var cycleId = Guid.NewGuid();
            var cycleSequence = index + 1;
            var commands = BuildCommands(
                decision,
                cycleId,
                cycleSequence,
                cycleStart,
                currentAirInletOpening,
                currentVariableFrequency,
                currentAlternateSlot,
                options);

            cycles.Add(new VentilationCyclePlan
            {
                CycleId = cycleId,
                CycleSequence = cycleSequence,
                PlanRevision = planRevision,
                StartTime = cycleStart,
                EndTime = cycleEnd,
                IsFrozen = false,
                Mode = decision.Mode,
                Level = decision.TargetLevel,
                TargetAirVolume = decision.FinalDemandAirVolume ?? 0,
                PlannedAirVolume = decision.ExecutionTarget.PlannedAirVolume,
                VariableFanFrequency = decision.ExecutionTarget.VariableFanFrequency,
                FanOpenDurationSeconds = decision.ExecutionTarget.FanOpenDurationSeconds,
                AlternateRunCount = decision.ExecutionTarget.AlternateRunCount,
                AirInletOpeningPercent = decision.ExecutionTarget.AirInletOpeningPercent,
                Commands = commands
            });

            startTime = cycleEnd;
            currentAirInletOpening = decision.ExecutionTarget.AirInletOpeningPercent;
            currentVariableFrequency = decision.ExecutionTarget.VariableFanFrequency;
            currentAlternateSlot = UpdateAlternateSlot(currentAlternateSlot, decision.ExecutionTarget);
        }

        return new VentilationPlan
        {
            PlanRevision = planRevision,
            GeneratedAt = snapshot.Timestamp,
            FreezeLeadTime = options.FreezeLeadTime,
            Cycles = cycles
        };
    }

    private static IReadOnlyList<ControlCommand> BuildCommands(
        VentilationDecision decision,
        Guid cycleId,
        int cycleSequence,
        DateTimeOffset cycleStart,
        double previousAirInletOpening,
        int previousVariableFrequency,
        int currentAlternateSlot,
        EnvironmentControlPlannerOptions options)
    {
        var commands = new List<ControlCommand>();
        var targetAirInletOpening = decision.ExecutionTarget.AirInletOpeningPercent;
        var targetVariableFrequency = decision.ExecutionTarget.VariableFanFrequency;

        var airInletMovesFirst = targetAirInletOpening > previousAirInletOpening;
        var fanActionTime = airInletMovesFirst
            ? cycleStart.Add(options.AirInletLeadTime)
            : cycleStart;
        var airInletActionTime = airInletMovesFirst
            ? cycleStart
            : targetAirInletOpening < previousAirInletOpening
                ? cycleStart.Add(options.AirInletLeadTime)
                : cycleStart;

        AppendAirInletCommands(commands, decision.ExecutionTarget, cycleId, cycleSequence, airInletActionTime, airInletMovesFirst);
        AppendVariableFanCommands(commands, decision.ExecutionTarget, cycleId, cycleSequence, fanActionTime, previousVariableFrequency, targetVariableFrequency);
        AppendFixedFanCommands(commands, decision.ExecutionTarget, cycleId, cycleSequence, fanActionTime, currentAlternateSlot);

        return commands
            .OrderBy(command => command.Timestamp)
            .ThenBy(command => command.EquipmentType)
            .ThenBy(command => command.EquipmentId, StringComparer.Ordinal)
            .ToList();
    }

    private static void AppendAirInletCommands(
        ICollection<ControlCommand> commands,
        VentilationExecutionTarget target,
        Guid cycleId,
        int cycleSequence,
        DateTimeOffset timestamp,
        bool airInletMovesFirst)
    {
        var airInletTargets = target.AirInletTargets.Count == 0
            ? new[]
            {
                new AirInletTarget
                {
                    EquipmentId = "AirInlet.Main",
                    OpeningPercent = target.AirInletOpeningPercent
                }
            }
            : target.AirInletTargets;

        foreach (var airInletTarget in airInletTargets)
        {
            commands.Add(new ControlCommand
            {
                Timestamp = timestamp,
                EquipmentType = ControlledEquipmentType.AirInlet,
                EquipmentId = airInletTarget.EquipmentId,
                CommandType = ControlCommandType.SetOpening,
                Value = airInletTarget.OpeningPercent,
                Unit = "%",
                Reason = airInletMovesFirst ? "增风时小窗先动作" : "减风时小窗后动作",
                CycleId = cycleId,
                CycleSequence = cycleSequence
            });
        }
    }

    private static void AppendVariableFanCommands(
        ICollection<ControlCommand> commands,
        VentilationExecutionTarget target,
        Guid cycleId,
        int cycleSequence,
        DateTimeOffset timestamp,
        int previousVariableFrequency,
        int targetVariableFrequency)
    {
        if (targetVariableFrequency == previousVariableFrequency)
        {
            return;
        }

        foreach (var variableFan in ResolveVariableFans(target))
        {
            commands.Add(new ControlCommand
            {
                Timestamp = timestamp,
                EquipmentType = ControlledEquipmentType.VariableFanGroup,
                EquipmentId = variableFan.Name ?? variableFan.ModelName ?? "VariableFan.Unknown",
                CommandType = ControlCommandType.SetFrequency,
                Value = targetVariableFrequency,
                Unit = "Hz",
                Reason = "按档位优先调节变频风机",
                CycleId = cycleId,
                CycleSequence = cycleSequence
            });
        }
    }

    private static void AppendFixedFanCommands(
        ICollection<ControlCommand> commands,
        VentilationExecutionTarget target,
        Guid cycleId,
        int cycleSequence,
        DateTimeOffset cycleStart,
        int currentAlternateSlot)
    {
        if (target.Mode == VentilationMode.LongitudinalVentilation)
        {
            foreach (var fanUnit in target.LongitudinalLevel?.VenFanUnitList ?? Array.Empty<FanUnitConfiguration>())
            {
                if (fanUnit.OperationMode == FanOperationMode.Closed)
                {
                    continue;
                }

                AppendTurnOn(commands, fanUnit.Name, cycleId, cycleSequence, cycleStart, "纵向档位风机运行");
            }

            return;
        }

        var fixedFans = target.TransitionalLevel?.FanUnitList ?? Array.Empty<FanUnitConfiguration>();
        var openDuration = Math.Max(target.FanOpenDurationSeconds, 0);
        var alternateFans = fixedFans.Where(fan => fan.OperationMode == FanOperationMode.Alternately).ToList();
        var alternateSelection = SelectAlternateFans(alternateFans, target.AlternateRunCount, currentAlternateSlot);

        foreach (var fanUnit in fixedFans)
        {
            if (fanUnit.OperationMode == FanOperationMode.Closed)
            {
                continue;
            }

            if (fanUnit.OperationMode == FanOperationMode.Sustain)
            {
                AppendTurnOn(commands, fanUnit.Name, cycleId, cycleSequence, cycleStart, "常开风机持续运行");
                continue;
            }

            if (fanUnit.OperationMode == FanOperationMode.Alternately)
            {
                if (!alternateSelection.Contains(fanUnit) || openDuration <= 0)
                {
                    continue;
                }

                AppendTurnOn(commands, fanUnit.Name, cycleId, cycleSequence, cycleStart, "按周期交替运行");
                AppendTurnOff(commands, fanUnit.Name, cycleId, cycleSequence, cycleStart.AddSeconds(openDuration), "达到交替风机开启时长");
                continue;
            }

            if (fanUnit.OperationMode != FanOperationMode.Circulate || openDuration <= 0)
            {
                continue;
            }

            AppendTurnOn(commands, fanUnit.Name, cycleId, cycleSequence, cycleStart, "按周期运行");
            AppendTurnOff(commands, fanUnit.Name, cycleId, cycleSequence, cycleStart.AddSeconds(openDuration), "达到周期内开启时长");
        }
    }

    private static HashSet<FanUnitConfiguration> SelectAlternateFans(
        IReadOnlyList<FanUnitConfiguration> alternateFans,
        int requestedCount,
        int currentAlternateSlot)
    {
        var selected = new HashSet<FanUnitConfiguration>();
        if (alternateFans.Count == 0 || requestedCount <= 0)
        {
            return selected;
        }

        var count = Math.Min(requestedCount, alternateFans.Count);
        for (var index = 0; index < count; index++)
        {
            selected.Add(alternateFans[(currentAlternateSlot + index) % alternateFans.Count]);
        }

        return selected;
    }

    private static void AppendTurnOn(
        ICollection<ControlCommand> commands,
        string? equipmentId,
        Guid cycleId,
        int cycleSequence,
        DateTimeOffset timestamp,
        string reason)
    {
        if (string.IsNullOrWhiteSpace(equipmentId))
        {
            return;
        }

        commands.Add(new ControlCommand
        {
            Timestamp = timestamp,
            EquipmentType = ControlledEquipmentType.FixedFanGroup,
            EquipmentId = equipmentId,
            CommandType = ControlCommandType.TurnOn,
            Reason = reason,
            CycleId = cycleId,
            CycleSequence = cycleSequence
        });
    }

    private static void AppendTurnOff(
        ICollection<ControlCommand> commands,
        string? equipmentId,
        Guid cycleId,
        int cycleSequence,
        DateTimeOffset timestamp,
        string reason)
    {
        if (string.IsNullOrWhiteSpace(equipmentId))
        {
            return;
        }

        commands.Add(new ControlCommand
        {
            Timestamp = timestamp,
            EquipmentType = ControlledEquipmentType.FixedFanGroup,
            EquipmentId = equipmentId,
            CommandType = ControlCommandType.TurnOff,
            Reason = reason,
            CycleId = cycleId,
            CycleSequence = cycleSequence
        });
    }

    private static int UpdateAlternateSlot(int currentAlternateSlot, VentilationExecutionTarget target)
    {
        var alternateFanCount = target.TransitionalLevel?.FanUnitList.Count(fan => fan.OperationMode == FanOperationMode.Alternately) ?? 0;
        if (alternateFanCount == 0 || target.AlternateRunCount <= 0)
        {
            return currentAlternateSlot;
        }

        return (currentAlternateSlot + target.AlternateRunCount) % alternateFanCount;
    }

    private static IReadOnlyList<VariableFanUnitConfiguration> ResolveVariableFans(VentilationExecutionTarget target) =>
        target.TransitionalLevel?.VariableFanUnitList
        ?? target.LongitudinalLevel?.VariableFanUnitList
        ?? Array.Empty<VariableFanUnitConfiguration>();
}
