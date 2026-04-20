using System.Text;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Runtime.Controllers;
using Awing.EnvironmentControl.Domain.Decisions.StateMachine;
using Awing.EnvironmentControl.Validation.Models;

namespace Awing.EnvironmentControl.Validation.Services;

public sealed class ParallelControllerComparisonService
{
    private readonly IEnvironmentController _legacyController;
    private readonly IEnvironmentController _stateMachineController;

    public ParallelControllerComparisonService()
        : this(new EnvironmentController(), new StateMachineEnvironmentController())
    {
    }

    public ParallelControllerComparisonService(
        IEnvironmentController legacyController,
        IEnvironmentController stateMachineController)
    {
        _legacyController = legacyController;
        _stateMachineController = stateMachineController;
    }

    public ParallelControllerComparisonResult CompareScenario(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlScenario scenario,
        EnvironmentSimulationSignalProfile? signalProfile = null,
        EnvironmentSimulationOptions? simulationOptions = null,
        int tickCount = 24,
        ControllerComparisonOptions? comparisonOptions = null)
    {
        simulationOptions ??= new EnvironmentSimulationOptions();
        var inputSource = new ScenarioEnvironmentInputSource(scenario, simulationOptions.StartTime, signalProfile);
        var inputs = new List<EnvironmentControlInputFrame>(tickCount);
        var timestamp = simulationOptions.StartTime;

        for (var step = 0; step < tickCount; step++)
        {
            inputs.Add(inputSource.CreateInputFrame(timestamp));
            timestamp = timestamp.Add(simulationOptions.SimulationStep);
        }

        return CompareInputSequence(
            configuration,
            inputs,
            simulationOptions.ToPlannerOptions(),
            comparisonOptions);
    }

    public ParallelControllerComparisonResult CompareInputSequence(
        EnvironmentControlConfiguration configuration,
        IEnumerable<EnvironmentControlInputFrame> inputs,
        EnvironmentControlPlannerOptions? plannerOptions = null,
        ControllerComparisonOptions? comparisonOptions = null)
    {
        plannerOptions ??= new EnvironmentControlPlannerOptions();
        comparisonOptions ??= new ControllerComparisonOptions();

        var legacyState = EnvironmentControlState.Empty;
        var stateMachineState = EnvironmentControlState.Empty;
        var logs = new List<string>();
        var tickComparisons = new List<ControllerTickComparison>();
        var allDifferences = new List<ControllerDifference>();

        foreach (var item in inputs.Select((input, index) => new { input, index }))
        {
            var legacyTick = _legacyController.Tick(configuration, item.input, legacyState, plannerOptions);
            var stateMachineTick = _stateMachineController.Tick(configuration, item.input, stateMachineState, plannerOptions);
            var differences = CompareTicks(item.index, item.input.Timestamp, legacyTick, stateMachineTick, comparisonOptions);
            var reviewLog = BuildReviewLog(item.index, legacyTick, stateMachineTick, differences, comparisonOptions);

            tickComparisons.Add(new ControllerTickComparison
            {
                Step = item.index,
                Timestamp = item.input.Timestamp,
                InputFrame = item.input,
                LegacyTick = legacyTick,
                StateMachineTick = stateMachineTick,
                Differences = differences,
                ReviewLog = reviewLog
            });

            logs.Add(reviewLog);
            allDifferences.AddRange(differences);

            legacyState = legacyTick.StateAfter;
            stateMachineState = stateMachineTick.StateAfter;
        }

        logs.Add($"Summary: ticks={tickComparisons.Count}, differences={allDifferences.Count}, passed={allDifferences.Count == 0}");

        return new ParallelControllerComparisonResult
        {
            Logs = logs,
            TickComparisons = tickComparisons,
            Differences = allDifferences,
            Passed = allDifferences.Count == 0
        };
    }

    private static IReadOnlyList<ControllerDifference> CompareTicks(
        int step,
        DateTimeOffset timestamp,
        EnvironmentControlTickResult legacyTick,
        EnvironmentControlTickResult stateMachineTick,
        ControllerComparisonOptions options)
    {
        var differences = new List<ControllerDifference>();

        CompareValue(differences, step, timestamp, "Decision", "DesiredMode", legacyTick.DesiredMode, stateMachineTick.DesiredMode);
        CompareValue(differences, step, timestamp, "Decision", "Mode", legacyTick.Mode, stateMachineTick.Mode);
        CompareValue(differences, step, timestamp, "Decision", "Level", legacyTick.Level, stateMachineTick.Level);
        CompareValue(differences, step, timestamp, "Decision", "RequestedLevel", legacyTick.RequestedLevel, stateMachineTick.RequestedLevel);
        CompareValue(differences, step, timestamp, "Decision", "ExecutionPhase", legacyTick.ExecutionPhase, stateMachineTick.ExecutionPhase);
        CompareDouble(differences, step, timestamp, "AirVolume", "DemandAirVolume", legacyTick.DemandAirVolume, stateMachineTick.DemandAirVolume, options.NumericTolerance);
        CompareDouble(differences, step, timestamp, "AirVolume", "PlannedAirVolume", legacyTick.PlannedAirVolume, stateMachineTick.PlannedAirVolume, options.NumericTolerance);

        CompareCycle(differences, step, timestamp, "CurrentCycle", legacyTick.CurrentCycle, stateMachineTick.CurrentCycle, options.NumericTolerance);
        ComparePlannedCycles(differences, step, timestamp, legacyTick.PlannedCycles, stateMachineTick.PlannedCycles, options);
        CompareRules(differences, step, timestamp, legacyTick.TriggeredRules, stateMachineTick.TriggeredRules);
        CompareEvents(differences, step, timestamp, legacyTick.Events, stateMachineTick.Events, options);
        CompareValue(differences, step, timestamp, "Narrative", "Reason", legacyTick.Reason, stateMachineTick.Reason);

        return differences;
    }

    private static string BuildReviewLog(
        int step,
        EnvironmentControlTickResult legacyTick,
        EnvironmentControlTickResult stateMachineTick,
        IReadOnlyList<ControllerDifference> differences,
        ControllerComparisonOptions options)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"[{step:000}] {legacyTick.Timestamp:yyyy-MM-dd HH:mm:ss zzz}");
        builder.AppendLine($"  Input: indoor={FormatNumber(legacyTick.InputFrame.IndoorAvgTemp)}, outdoor={FormatNumber(legacyTick.InputFrame.OutdoorTemp)}, humidity={FormatNumber(legacyTick.InputFrame.Humidity)}, co2={FormatValue(legacyTick.InputFrame.CO2)}, nh3={FormatValue(legacyTick.InputFrame.NH3)}");
        builder.AppendLine($"  Legacy: {FormatTickSummary(legacyTick)}");
        builder.AppendLine($"  StateMachine: {FormatTickSummary(stateMachineTick)}");
        builder.AppendLine($"  LegacyEvents: {FormatEvents(legacyTick.Events, options.EventPreviewCount)}");
        builder.AppendLine($"  StateMachineEvents: {FormatEvents(stateMachineTick.Events, options.EventPreviewCount)}");

        if (options.IncludeReasonsInLogs)
        {
            builder.AppendLine($"  LegacyReason: {legacyTick.Reason ?? "-"}");
            builder.AppendLine($"  StateMachineReason: {stateMachineTick.Reason ?? "-"}");
        }

        if (differences.Count == 0)
        {
            builder.Append("  Diff: none");
        }
        else
        {
            builder.AppendLine("  Diff:");
            foreach (var difference in differences)
            {
                builder.AppendLine($"    - [{difference.Category}] {difference.Field}: legacy={difference.LegacyValue ?? "-"}, stateMachine={difference.StateMachineValue ?? "-"}{(string.IsNullOrWhiteSpace(difference.Details) ? string.Empty : $", {difference.Details}")}");
            }
        }

        return builder.ToString().TrimEnd();
    }

    private static string FormatTickSummary(EnvironmentControlTickResult tick)
    {
        var cycle = tick.CurrentCycle;
        return $"desired={tick.DesiredMode}, mode={tick.Mode}, level={tick.Level ?? "-"}, requested={tick.RequestedLevel ?? "-"}, phase={tick.ExecutionPhase}, demand={FormatNumber(tick.DemandAirVolume)}, planned={FormatNumber(tick.PlannedAirVolume)}, cycle={FormatCycleSignature(cycle)}, rules={FormatRules(tick.TriggeredRules)}";
    }

    private static void CompareCycle(
        ICollection<ControllerDifference> differences,
        int step,
        DateTimeOffset timestamp,
        string fieldPrefix,
        EnvironmentControlCycle? legacyCycle,
        EnvironmentControlCycle? stateMachineCycle,
        double numericTolerance)
    {
        CompareValue(differences, step, timestamp, "Cycle", $"{fieldPrefix}.Sequence", legacyCycle?.CycleSequence, stateMachineCycle?.CycleSequence);
        CompareValue(differences, step, timestamp, "Cycle", $"{fieldPrefix}.Mode", legacyCycle?.Mode, stateMachineCycle?.Mode);
        CompareValue(differences, step, timestamp, "Cycle", $"{fieldPrefix}.Level", legacyCycle?.Level, stateMachineCycle?.Level);
        CompareValue(differences, step, timestamp, "Cycle", $"{fieldPrefix}.StartTime", legacyCycle?.StartTime, stateMachineCycle?.StartTime);
        CompareValue(differences, step, timestamp, "Cycle", $"{fieldPrefix}.EndTime", legacyCycle?.EndTime, stateMachineCycle?.EndTime);
        CompareValue(differences, step, timestamp, "Cycle", $"{fieldPrefix}.Frozen", legacyCycle?.IsFrozen, stateMachineCycle?.IsFrozen);
        CompareDouble(differences, step, timestamp, "Cycle", $"{fieldPrefix}.PlannedAirVolume", legacyCycle?.PlannedAirVolume, stateMachineCycle?.PlannedAirVolume, numericTolerance);
        CompareDouble(differences, step, timestamp, "Cycle", $"{fieldPrefix}.AirInletOpeningPercent", legacyCycle?.AirInletOpeningPercent, stateMachineCycle?.AirInletOpeningPercent, numericTolerance);
        CompareValue(differences, step, timestamp, "Cycle", $"{fieldPrefix}.VariableFanFrequency", legacyCycle?.VariableFanFrequency, stateMachineCycle?.VariableFanFrequency);
        CompareValue(differences, step, timestamp, "Cycle", $"{fieldPrefix}.FanOpenDurationSeconds", legacyCycle?.FanOpenDurationSeconds, stateMachineCycle?.FanOpenDurationSeconds);
        CompareValue(differences, step, timestamp, "Cycle", $"{fieldPrefix}.AlternateRunCount", legacyCycle?.AlternateRunCount, stateMachineCycle?.AlternateRunCount);
    }

    private static void ComparePlannedCycles(
        ICollection<ControllerDifference> differences,
        int step,
        DateTimeOffset timestamp,
        IReadOnlyList<EnvironmentControlCycle> legacyCycles,
        IReadOnlyList<EnvironmentControlCycle> stateMachineCycles,
        ControllerComparisonOptions options)
    {
        if (legacyCycles.Count != stateMachineCycles.Count)
        {
            differences.Add(CreateDifference(
                step,
                timestamp,
                "Plan",
                "PlannedCycles.Count",
                legacyCycles.Count.ToString(),
                stateMachineCycles.Count.ToString(),
                null));
        }

        var previewCount = Math.Min(Math.Max(options.PlannedCyclePreviewCount, 1), Math.Max(legacyCycles.Count, stateMachineCycles.Count));
        for (var index = 0; index < previewCount; index++)
        {
            var legacyCycle = index < legacyCycles.Count ? legacyCycles[index] : null;
            var stateMachineCycle = index < stateMachineCycles.Count ? stateMachineCycles[index] : null;
            var legacySignature = FormatCycleSignature(legacyCycle);
            var stateMachineSignature = FormatCycleSignature(stateMachineCycle);
            if (!string.Equals(legacySignature, stateMachineSignature, StringComparison.Ordinal))
            {
                differences.Add(CreateDifference(
                    step,
                    timestamp,
                    "Plan",
                    $"PlannedCycles[{index}]",
                    legacySignature,
                    stateMachineSignature,
                    "preview mismatch"));
            }
        }
    }

    private static void CompareRules(
        ICollection<ControllerDifference> differences,
        int step,
        DateTimeOffset timestamp,
        IReadOnlyList<string> legacyRules,
        IReadOnlyList<string> stateMachineRules)
    {
        var legacyValue = FormatRules(legacyRules);
        var stateMachineValue = FormatRules(stateMachineRules);
        if (!string.Equals(legacyValue, stateMachineValue, StringComparison.Ordinal))
        {
            differences.Add(CreateDifference(step, timestamp, "Rules", "TriggeredRules", legacyValue, stateMachineValue, null));
        }
    }

    private static void CompareEvents(
        ICollection<ControllerDifference> differences,
        int step,
        DateTimeOffset timestamp,
        IReadOnlyList<EnvironmentControlEvent> legacyEvents,
        IReadOnlyList<EnvironmentControlEvent> stateMachineEvents,
        ControllerComparisonOptions options)
    {
        if (legacyEvents.Count != stateMachineEvents.Count)
        {
            differences.Add(CreateDifference(
                step,
                timestamp,
                "Events",
                "Count",
                legacyEvents.Count.ToString(),
                stateMachineEvents.Count.ToString(),
                null));
        }

        var legacyPreview = string.Join(" | ", legacyEvents.Take(options.EventPreviewCount).Select(FormatEventSignature));
        var stateMachinePreview = string.Join(" | ", stateMachineEvents.Take(options.EventPreviewCount).Select(FormatEventSignature));
        if (!string.Equals(legacyPreview, stateMachinePreview, StringComparison.Ordinal))
        {
            differences.Add(CreateDifference(step, timestamp, "Events", "Preview", legacyPreview, stateMachinePreview, null));
        }
    }

    private static void CompareDouble(
        ICollection<ControllerDifference> differences,
        int step,
        DateTimeOffset timestamp,
        string category,
        string field,
        double? legacyValue,
        double? stateMachineValue,
        double tolerance)
    {
        if (legacyValue is null && stateMachineValue is null)
        {
            return;
        }

        if (legacyValue is null || stateMachineValue is null || Math.Abs(legacyValue.Value - stateMachineValue.Value) > tolerance)
        {
            differences.Add(CreateDifference(
                step,
                timestamp,
                category,
                field,
                FormatNumber(legacyValue),
                FormatNumber(stateMachineValue),
                $"tolerance={tolerance:0.###}"));
        }
    }

    private static void CompareValue<T>(
        ICollection<ControllerDifference> differences,
        int step,
        DateTimeOffset timestamp,
        string category,
        string field,
        T legacyValue,
        T stateMachineValue)
    {
        if (Equals(legacyValue, stateMachineValue))
        {
            return;
        }

        differences.Add(CreateDifference(
            step,
            timestamp,
            category,
            field,
            FormatValue(legacyValue),
            FormatValue(stateMachineValue),
            null));
    }

    private static ControllerDifference CreateDifference(
        int step,
        DateTimeOffset timestamp,
        string category,
        string field,
        string? legacyValue,
        string? stateMachineValue,
        string? details) =>
        new()
        {
            Step = step,
            Timestamp = timestamp,
            Category = category,
            Field = field,
            LegacyValue = legacyValue,
            StateMachineValue = stateMachineValue,
            Details = details
        };

    private static string FormatCycleSignature(EnvironmentControlCycle? cycle)
    {
        if (cycle is null)
        {
            return "-";
        }

        return $"#{cycle.CycleSequence}:{cycle.Mode}/{cycle.Level ?? "-"}/{cycle.StartTime:HH:mm:ss}-{cycle.EndTime:HH:mm:ss}/frozen={cycle.IsFrozen}/planned={cycle.PlannedAirVolume:0.##}/inlet={cycle.AirInletOpeningPercent:0.##}/freq={cycle.VariableFanFrequency}/open={cycle.FanOpenDurationSeconds}/alt={cycle.AlternateRunCount}";
    }

    private static string FormatEvents(IReadOnlyList<EnvironmentControlEvent> events, int previewCount)
    {
        if (events.Count == 0)
        {
            return "(none)";
        }

        var preview = string.Join(" | ", events.Take(previewCount).Select(FormatEventSignature));
        return events.Count > previewCount ? $"{preview} | ... total={events.Count}" : preview;
    }

    private static string FormatEventSignature(EnvironmentControlEvent item) =>
        $"{item.Timestamp:HH:mm:ss}:{item.Type}/{item.CycleSequence?.ToString() ?? "-"}/{item.Label ?? "-"}";

    private static string FormatRules(IReadOnlyList<string> rules) =>
        rules.Count == 0 ? "-" : string.Join(", ", rules.Distinct(StringComparer.Ordinal));

    private static string FormatNumber(double? value) =>
        value?.ToString("0.##") ?? "-";

    private static string FormatValue<T>(T value) =>
        value?.ToString() ?? "-";
}
