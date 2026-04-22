using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Planning;

/// <summary>
/// 根据本轮决策生成“候选计划”。
/// 这里不处理冻结/替换，只负责把一个执行目标展开成未来若干周期的周期计划和命令序列。
/// </summary>
public sealed class CyclePlanner
{
    /// <summary>
    /// 把本拍决策展开成候选周期计划。
    /// 当前实现采用“固定执行目标向后平铺 N 个周期”的方式，后续是否真正发布由 Merge 决定。
    /// </summary>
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

        // 当前实现的候选计划是“把本轮 decision.ExecutionTarget 向后平铺 N 个周期”。
        // 真正哪些周期能发布，要由 PlanMergeService 再结合 freeze window 裁剪。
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
                WasAdjustedInCycle = false,
                OriginalFanOpenDurationSeconds = decision.ExecutionTarget.FanOpenDurationSeconds,
                OriginalEndTime = cycleEnd,
                InCycleAdjustmentSummary = null,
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

    /// <summary>
    /// 一个周期内的命令时间编排。
    /// 这里体现了执行层约束，而不是业务风量求解：
    /// - 增风时风窗先动、风机后动；
    /// - 减风时风机先动、风窗后动；
    /// - 固定风机、变频风机、风窗分别映射成独立命令。
    /// </summary>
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

    /// <summary>
    /// 若执行目标没有显式给出风窗列表，则退化成一个默认主风窗目标。
    /// 这样规划层永远能生成完整命令，不依赖 UI/上游是否已经分解到单设备。
    /// </summary>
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

    /// <summary>
    /// 仅在变频目标频率变化时生成命令。
    /// 若频率不变，则认为当前周期无需额外调频动作。
    /// </summary>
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

    /// <summary>
    /// 过渡通风下固定风机的排程逻辑：
    /// - Sustain：整周期常开；
    /// - Alternately：按当前交替槽位选择若干台，在 openDuration 内运行；
    /// - Circulate：按 openDuration 做开/关。
    /// 纵向通风则直接按纵向档位清单展开。
    /// </summary>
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

    /// <summary>
    /// 从交替风机集合中选出本周期应运行的子集。
    /// 选择依据是当前交替槽位与期望运行台数。
    /// </summary>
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

    /// <summary>
    /// 周期结束后推进交替槽位。
    /// 用于让下一周期轮到另一批交替风机运行。
    /// </summary>
    private static int UpdateAlternateSlot(int currentAlternateSlot, VentilationExecutionTarget target)
    {
        var alternateFanCount = target.TransitionalLevel?.FanUnitList.Count(fan => fan.OperationMode == FanOperationMode.Alternately) ?? 0;
        if (alternateFanCount == 0 || target.AlternateRunCount <= 0)
        {
            return currentAlternateSlot;
        }

        return (currentAlternateSlot + target.AlternateRunCount) % alternateFanCount;
    }

    /// <summary>
    /// 从执行目标里取出当前模式下应被视为“变频风机组”的设备集合。
    /// </summary>
    private static IReadOnlyList<VariableFanUnitConfiguration> ResolveVariableFans(VentilationExecutionTarget target) =>
        target.TransitionalLevel?.VariableFanUnitList
        ?? target.LongitudinalLevel?.VariableFanUnitList
        ?? Array.Empty<VariableFanUnitConfiguration>();
}
