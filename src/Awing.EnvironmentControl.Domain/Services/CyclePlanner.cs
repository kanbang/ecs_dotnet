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
                cycleEnd,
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
        DateTimeOffset cycleEnd,
        double previousAirInletOpening,
        int previousVariableFrequency,
        int currentAlternateSlot,
        EnvironmentControlPlannerOptions options)
    {
        var commands = new List<ControlCommand>();
        var targetAirInletOpening = decision.ExecutionTarget.AirInletOpeningPercent;
        var targetVariableFrequency = decision.ExecutionTarget.VariableFanFrequency;

        var airInletMovingEarlier = targetAirInletOpening > previousAirInletOpening;
        var fanActionTime = airInletMovingEarlier
            ? cycleStart.Add(options.AirInletLeadTime)
            : cycleStart;
        var airInletActionTime = airInletMovingEarlier
            ? cycleStart
            : targetAirInletOpening < previousAirInletOpening
                ? cycleStart.Add(options.AirInletLeadTime)
                : cycleStart;

        if (targetAirInletOpening != previousAirInletOpening)
        {
            commands.Add(new ControlCommand
            {
                Timestamp = airInletActionTime,
                EquipmentType = ControlledEquipmentType.AirInlet,
                EquipmentId = "AirInlet.Main",
                CommandType = ControlCommandType.SetOpening,
                Value = targetAirInletOpening,
                Unit = "%",
                Reason = airInletMovingEarlier ? "增风时先开小窗。" : "减风时后关小窗。",
                CycleId = cycleId,
                CycleSequence = cycleSequence
            });
        }

        if (decision.ExecutionTarget.TransitionalLevel?.VariableFanUnitList.Count > 0
            || decision.ExecutionTarget.LongitudinalLevel?.VariableFanUnitList.Count > 0)
        {
            if (targetVariableFrequency != previousVariableFrequency)
            {
                foreach (var variableFan in ResolveVariableFans(decision.ExecutionTarget))
                {
                    commands.Add(new ControlCommand
                    {
                        Timestamp = fanActionTime,
                        EquipmentType = ControlledEquipmentType.VariableFanGroup,
                        EquipmentId = variableFan.Name ?? variableFan.ModelName ?? "VariableFan.Unknown",
                        CommandType = ControlCommandType.SetFrequency,
                        Value = targetVariableFrequency,
                        Unit = "Hz",
                        Reason = "按档位细调结果设置变频频率。",
                        CycleId = cycleId,
                        CycleSequence = cycleSequence
                    });
                }
            }
        }

        AppendFixedFanCommands(commands, decision.ExecutionTarget, cycleId, cycleSequence, fanActionTime, cycleEnd, currentAlternateSlot);

        return commands
            .OrderBy(command => command.Timestamp)
            .ThenBy(command => command.EquipmentType)
            .ThenBy(command => command.EquipmentId, StringComparer.Ordinal)
            .ToList();
    }

    private static void AppendFixedFanCommands(
        ICollection<ControlCommand> commands,
        VentilationExecutionTarget target,
        Guid cycleId,
        int cycleSequence,
        DateTimeOffset cycleStart,
        DateTimeOffset cycleEnd,
        int currentAlternateSlot)
    {
        if (target.Mode == VentilationMode.LongitudinalVentilation)
        {
            foreach (var fanUnit in target.LongitudinalLevel?.VenFanUnitList ?? Array.Empty<FanUnitConfiguration>())
            {
                AppendTurnOn(commands, fanUnit.Name, cycleId, cycleSequence, cycleStart, "纵向通风档位风机运行。");
            }

            return;
        }

        var fixedFans = target.TransitionalLevel?.FanUnitList ?? Array.Empty<FanUnitConfiguration>();
        var alternateFans = fixedFans.Where(IsAlternateFan).ToList();
        var alternateSelection = SelectAlternateFans(alternateFans, target.AlternateRunCount, currentAlternateSlot);

        foreach (var fanUnit in fixedFans)
        {
            if (IsSustainFan(fanUnit))
            {
                AppendTurnOn(commands, fanUnit.Name, cycleId, cycleSequence, cycleStart, "档位常开风机。");
                continue;
            }

            if (IsAlternateFan(fanUnit) && !alternateSelection.Contains(fanUnit))
            {
                continue;
            }

            var openDuration = Math.Max(target.FanOpenDurationSeconds, target.MinimumOpenDurationSeconds);
            if (openDuration <= 0)
            {
                continue;
            }

            AppendTurnOn(commands, fanUnit.Name, cycleId, cycleSequence, cycleStart, "按通风周期开启风机。");
            AppendTurnOff(commands, fanUnit.Name, cycleId, cycleSequence, cycleStart.AddSeconds(openDuration), "达到周期内计划开启时长。");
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
        var alternateFanCount = target.TransitionalLevel?.FanUnitList.Count(IsAlternateFan) ?? 0;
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

    private static bool IsSustainFan(FanUnitConfiguration fan) =>
        ContainsMode(fan.OperatingMode, "sustain")
        || ContainsMode(fan.OperatingMode, "always")
        || ContainsMode(fan.OperatingMode, "常开");

    private static bool IsAlternateFan(FanUnitConfiguration fan) =>
        ContainsMode(fan.OperatingMode, "alternate")
        || ContainsMode(fan.OperatingMode, "交替");

    private static bool ContainsMode(string? value, string token) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Contains(token, StringComparison.OrdinalIgnoreCase);
}
