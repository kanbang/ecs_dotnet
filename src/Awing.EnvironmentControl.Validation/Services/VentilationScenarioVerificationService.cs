using System.Text;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Runtime.Context;
using Awing.EnvironmentControl.Domain.Runtime.Controllers;

namespace Awing.EnvironmentControl.Validation.Services;

public sealed class VentilationScenarioVerificationService
{
    private readonly ContextResolver _contextResolver;
    private readonly IEnvironmentController _controller;

    public VentilationScenarioVerificationService()
        : this(new ContextResolver(), new EnvironmentController())
    {
    }

    public VentilationScenarioVerificationService(
        ContextResolver contextResolver,
        IEnvironmentController controller)
    {
        _contextResolver = contextResolver;
        _controller = controller;
    }

    public VentilationScenarioVerificationResult VerifyMinimumToLongitudinal(
        EnvironmentControlConfiguration configuration,
        DateTimeOffset startTime,
        int tickCount = 16)
    {
        var baseSnapshot = new EnvironmentControlSnapshot
        {
            Timestamp = startTime,
            DayAge = configuration.Breeding.DayAge,
            CurrentQuantity = configuration.Breeding.CurrentQuantity,
            IndoorAvgTemp = 25,
            OutdoorTemp = 28,
            Humidity = 70,
            CO2 = 1200,
            NH3 = 0,
            WindSpeed = configuration.Ventilation.Strategy.LongitudinalVentilation.MinWindSpeedLimit + 0.5,
            Pressure = 0,
            IsDaytime = true,
            HeatingActive = false,
            AllowDehumidification = true,
            AllowLongitudinalVentilation = true,
            WetCurtainActive = false
        };

        var context = _contextResolver.Resolve(configuration, baseSnapshot);
        var comfort = context.ComfortTemperature ?? 24;
        var startLong = context.StartLongWindTemperature ?? comfort + 4;
        var outdoorThreshold = (context.LongitudinalLevelLimitTemperature ?? comfort) + configuration.Ventilation.Strategy.LongitudinalVentilation.OutLowTempLimitDeviation;
        var endIndoor = startLong + 5;
        var outdoor = outdoorThreshold + 2;

        var options = new EnvironmentControlPlannerOptions
        {
            PlanningCycleCount = 4,
            FreezeLeadTime = TimeSpan.FromSeconds(15),
            AirInletLeadTime = TimeSpan.FromSeconds(5)
        };

        var state = EnvironmentControlState.Empty;
        var timestamp = startTime;
        var logs = new List<string>();
        var findings = new List<string>();
        var ticks = new List<EnvironmentControlTickResult>();

        logs.Add($"Scenario start={startTime:yyyy-MM-dd HH:mm:ss zzz}");
        logs.Add($"ComfortTemperature={comfort:0.###}, StartLongWindTemperature={startLong:0.###}, OutdoorThreshold={outdoorThreshold:0.###}, OutdoorTempUsed={outdoor:0.###}");

        for (var step = 0; step < tickCount; step++)
        {
            var indoor = Interpolate(comfort - 1, endIndoor, tickCount, step);
            var input = new EnvironmentControlInputFrame
            {
                Timestamp = timestamp,
                DayAge = configuration.Breeding.DayAge,
                CurrentQuantity = configuration.Breeding.CurrentQuantity,
                IndoorAvgTemp = indoor,
                OutdoorTemp = outdoor,
                Humidity = 70,
                CO2 = 900,
                NH3 = 0,
                WindSpeed = configuration.Ventilation.Strategy.LongitudinalVentilation.MinWindSpeedLimit + 0.5,
                Pressure = 0,
                IsDaytime = true,
                HeatingActive = false,
                AllowDehumidification = true,
                AllowLongitudinalVentilation = true,
                WetCurtainActive = false
            };

            var tick = _controller.Tick(configuration, input, state, options);
            ticks.Add(tick);
            logs.Add(FormatTick(step, tick));

            ValidateTick(configuration, ticks, tick, findings, logs);

            state = tick.StateAfter;
            timestamp = tick.CurrentCycle?.EndTime ?? timestamp.AddSeconds(120);
        }

        ValidateScenarioSequence(ticks, findings, logs);

        return new VentilationScenarioVerificationResult
        {
            Logs = logs,
            Findings = findings,
            Passed = findings.Count == 0
        };
    }

    public VentilationScenarioVerificationResult VerifyInCycleAdjustment(
        EnvironmentControlConfiguration configuration,
        DateTimeOffset startTime,
        int tickCount = 40)
    {
        var options = new EnvironmentControlPlannerOptions
        {
            PlanningCycleCount = 6,
            FreezeLeadTime = TimeSpan.FromSeconds(15),
            AirInletLeadTime = TimeSpan.FromSeconds(5)
        };

        var state = EnvironmentControlState.Empty;
        var logs = new List<string>
        {
            $"Scenario start={startTime:yyyy-MM-dd HH:mm:ss zzz}",
            "Profile: indoor=23.0 + 1.8C/min, humidity=70, CO2=500, step@100s => indoor -3.5C, humidity -7, CO2 -1050, pressure -3"
        };
        var findings = new List<string>();
        var sawOpenDurationAdjustment = false;
        var sawCycleEndAdjustment = false;

        for (var step = 0; step < tickCount; step++)
        {
            var elapsedSeconds = step * 5d;
            var timestamp = startTime.AddSeconds(elapsedSeconds);
            var stepped = elapsedSeconds >= 100;
            var input = new EnvironmentControlInputFrame
            {
                Timestamp = timestamp,
                DayAge = configuration.Breeding.DayAge,
                CurrentQuantity = 40000,
                IndoorAvgTemp = 23 + (1.8 * (elapsedSeconds / 60d)) + (stepped ? -3.5 : 0),
                OutdoorTemp = 22,
                Humidity = 70 + (stepped ? -7 : 0),
                CO2 = 500 + (stepped ? -1050 : 0),
                NH3 = 0,
                WindSpeed = null,
                Pressure = 10 + (stepped ? -3 : 0),
                IsDaytime = true,
                HeatingActive = false,
                AllowDehumidification = true,
                AllowLongitudinalVentilation = false,
                WetCurtainActive = false
            };

            var tick = _controller.Tick(configuration, input, state, options);
            logs.Add(FormatInCycleAdjustmentTick(step, tick));

            if (tick.CurrentCycle?.WasAdjustedInCycle == true)
            {
                if ((tick.CurrentCycle.OriginalFanOpenDurationSeconds ?? tick.CurrentCycle.FanOpenDurationSeconds) != tick.CurrentCycle.FanOpenDurationSeconds)
                {
                    sawOpenDurationAdjustment = true;
                }

                if ((tick.CurrentCycle.OriginalEndTime ?? tick.CurrentCycle.EndTime) != tick.CurrentCycle.EndTime)
                {
                    sawCycleEndAdjustment = true;
                }
            }

            state = tick.StateAfter;
        }

        if (!sawOpenDurationAdjustment && !sawCycleEndAdjustment)
        {
            findings.Add("Scenario did not trigger any in-cycle adjustment.");
        }

        return new VentilationScenarioVerificationResult
        {
            Logs = logs,
            Findings = findings,
            Passed = findings.Count == 0
        };
    }

    private static void ValidateTick(
        EnvironmentControlConfiguration configuration,
        IReadOnlyList<EnvironmentControlTickResult> ticks,
        EnvironmentControlTickResult tick,
        ICollection<string> findings,
        ICollection<string> logs)
    {
        ValidateCycleSequence(tick, findings);
        ValidateModeAndLevelStep(configuration, ticks, findings);
        ValidateAirVolumeGradient(configuration, ticks, findings);
        ValidateCommandOrdering(tick, findings, logs);
        ValidateEquipmentParticipation(configuration, tick, findings);
    }

    private static void ValidateCycleSequence(EnvironmentControlTickResult tick, ICollection<string> findings)
    {
        var ordered = tick.PlannedCycles.OrderBy(item => item.CycleSequence).ToList();
        for (var index = 1; index < ordered.Count; index++)
        {
            if (ordered[index].CycleSequence != ordered[index - 1].CycleSequence + 1)
            {
                findings.Add($"Cycle sequence is not continuous at {tick.Timestamp:HH:mm:ss}: {ordered[index - 1].CycleSequence} -> {ordered[index].CycleSequence}");
            }
        }
    }

    private static void ValidateModeAndLevelStep(
        EnvironmentControlConfiguration configuration,
        IReadOnlyList<EnvironmentControlTickResult> ticks,
        ICollection<string> findings)
    {
        if (ticks.Count < 2)
        {
            return;
        }

        var previous = ticks[^2];
        var current = ticks[^1];
        var modeDelta = (int)current.Mode - (int)previous.Mode;
        if (Math.Abs(modeDelta) > 1)
        {
            findings.Add($"Mode jumped across more than one stage at {current.Timestamp:HH:mm:ss}: {previous.Mode} -> {current.Mode}");
        }

        if (current.Mode == previous.Mode)
        {
            var step = ResolveLevelStep(configuration, current.Mode, previous.Level, current.Level);
            if (Math.Abs(step) > 1)
            {
                findings.Add($"Level jumped across more than one stage at {current.Timestamp:HH:mm:ss}: {previous.Level} -> {current.Level}");
            }
        }
    }

    private static int ResolveLevelStep(
        EnvironmentControlConfiguration configuration,
        VentilationMode mode,
        string? previousLevel,
        string? currentLevel)
    {
        if (string.IsNullOrWhiteSpace(previousLevel) || string.IsNullOrWhiteSpace(currentLevel))
        {
            return 0;
        }

        var levels = mode == VentilationMode.LongitudinalVentilation
            ? configuration.Ventilation.LongitudinalLevels.Select(item => item.LevelName).Where(item => !string.IsNullOrWhiteSpace(item)).Cast<string>().ToList()
            : configuration.Ventilation.TransitionalLevels.OrderBy(item => item.Sort).Select(item => item.LevelName).Where(item => !string.IsNullOrWhiteSpace(item)).Cast<string>().ToList();

        var previousIndex = levels.IndexOf(previousLevel);
        var currentIndex = levels.IndexOf(currentLevel);
        return previousIndex < 0 || currentIndex < 0 ? 0 : currentIndex - previousIndex;
    }

    private static void ValidateAirVolumeGradient(
        EnvironmentControlConfiguration configuration,
        IReadOnlyList<EnvironmentControlTickResult> ticks,
        ICollection<string> findings)
    {
        if (ticks.Count < 2)
        {
            return;
        }

        var previous = ticks[^2];
        var current = ticks[^1];
        if (previous.PlannedAirVolume is null || current.PlannedAirVolume is null || previous.PlannedAirVolume <= 0)
        {
            return;
        }

        var ratio = Math.Abs(current.PlannedAirVolume.Value - previous.PlannedAirVolume.Value) / previous.PlannedAirVolume.Value;
        var maxVariation = ResolveMaxVariation(configuration, previous.Mode, current.Mode);
        if (ratio - maxVariation > 0.0001)
        {
            findings.Add($"Planned air volume exceeded max variation at {current.Timestamp:HH:mm:ss}: previous={previous.PlannedAirVolume:0.##}, current={current.PlannedAirVolume:0.##}, ratio={ratio:P1}, max={maxVariation:P1}");
        }
    }

    private static double ResolveMaxVariation(
        EnvironmentControlConfiguration configuration,
        VentilationMode previousMode,
        VentilationMode currentMode)
    {
        if (previousMode == VentilationMode.MiniVentilation && currentMode == VentilationMode.MiniVentilation)
        {
            return configuration.Ventilation.Strategy.MiniVentilation.MaxVariation / 100.0;
        }

        return configuration.Ventilation.Strategy.TransitionalVentilation.MaxVariation / 100.0;
    }

    private static void ValidateCommandOrdering(
        EnvironmentControlTickResult tick,
        ICollection<string> findings,
        ICollection<string> logs)
    {
        var currentCycle = tick.CurrentCycle;
        if (currentCycle is null)
        {
            return;
        }

        logs.Add($"  Commands: {(currentCycle.Commands.Count == 0 ? "(none)" : string.Join(" | ", currentCycle.Commands.Select(FormatCommand)))}");
        var airInletCommands = currentCycle.Commands.Where(item => item.EquipmentType == ControlledEquipmentType.AirInlet).ToList();
        var fanCommands = currentCycle.Commands.Where(item => item.EquipmentType != ControlledEquipmentType.AirInlet).ToList();
        if (airInletCommands.Count == 0 || fanCommands.Count == 0)
        {
            return;
        }

        var increasing = currentCycle.AirInletOpeningPercent > tick.StateBefore.CurrentAirInletOpeningPercent;
        var airInletTime = airInletCommands.Min(item => item.Timestamp);
        var fanTime = fanCommands.Min(item => item.Timestamp);
        var latestFanTime = fanCommands.Max(item => item.Timestamp);

        if (increasing && airInletTime > fanTime)
        {
            findings.Add($"Air inlet action is later than fan action during upgrade at {currentCycle.StartTime:HH:mm:ss}");
        }

        if (!increasing && currentCycle.AirInletOpeningPercent < tick.StateBefore.CurrentAirInletOpeningPercent && airInletTime < latestFanTime)
        {
            findings.Add($"Air inlet action is earlier than fan action during downgrade at {currentCycle.StartTime:HH:mm:ss}");
        }
    }

    private static void ValidateEquipmentParticipation(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlTickResult tick,
        ICollection<string> findings)
    {
        var currentCycle = tick.CurrentCycle;
        if (currentCycle is null)
        {
            return;
        }

        var fixedFanCommands = currentCycle.Commands
            .Where(item => item.EquipmentType == ControlledEquipmentType.FixedFanGroup)
            .GroupBy(item => item.EquipmentId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

        var longitudinalLevel = tick.Mode == VentilationMode.LongitudinalVentilation
            ? configuration.Ventilation.LongitudinalLevels.FirstOrDefault(item => string.Equals(item.LevelName, currentCycle.Level, StringComparison.Ordinal))
            : null;
        var transitionalLevel = tick.Mode == VentilationMode.LongitudinalVentilation
            ? null
            : configuration.Ventilation.TransitionalLevels.FirstOrDefault(item => string.Equals(item.LevelName, currentCycle.Level, StringComparison.Ordinal));
        var fixedFans = tick.Mode == VentilationMode.LongitudinalVentilation
            ? longitudinalLevel?.VenFanUnitList ?? Array.Empty<FanUnitConfiguration>()
            : transitionalLevel?.FanUnitList ?? Array.Empty<FanUnitConfiguration>();

        foreach (var fan in fixedFans)
        {
            fixedFanCommands.TryGetValue(fan.Name ?? string.Empty, out var commands);
            commands ??= [];

            if (IsCloseFan(fan) && commands.Count > 0)
            {
                findings.Add($"Close fan was scheduled at {currentCycle.StartTime:HH:mm:ss}: {fan.Name}");
            }

            if (IsSustainFan(fan) && commands.Any(item => item.CommandType == ControlCommandType.TurnOff))
            {
                findings.Add($"Sustain fan was turned off within cycle at {currentCycle.StartTime:HH:mm:ss}: {fan.Name}");
            }

            if ((IsCirculateFan(fan) || IsAlternateFan(fan))
                && currentCycle.FanOpenDurationSeconds > 0
                && commands.Any(item => item.CommandType == ControlCommandType.TurnOn))
            {
                var firstOn = commands.Where(item => item.CommandType == ControlCommandType.TurnOn).Min(item => item.Timestamp);
                var firstOff = commands.Where(item => item.CommandType == ControlCommandType.TurnOff).Select(item => (DateTimeOffset?)item.Timestamp).Min();
                if (firstOff is null)
                {
                    continue;
                }

                var openDuration = (firstOff.Value - firstOn).TotalSeconds;
                var maxOpenDuration = Math.Max(
                    currentCycle.EndTime.Subtract(currentCycle.StartTime).TotalSeconds - configuration.Ventilation.Strategy.AirVolumeChangeLimit.FanUnitMinCloseTime,
                    0);
                if (openDuration - maxOpenDuration > 0.5)
                {
                    findings.Add($"Fan open duration exceeded min-close constraint at {currentCycle.StartTime:HH:mm:ss}: {fan.Name}, open={openDuration:0.#}s, max={maxOpenDuration:0.#}s");
                }
            }
        }
    }

    private static void ValidateScenarioSequence(
        IReadOnlyList<EnvironmentControlTickResult> ticks,
        ICollection<string> findings,
        ICollection<string> logs)
    {
        var modes = ticks.Select(item => item.Mode).Distinct().ToList();
        if (!modes.Contains(VentilationMode.MiniVentilation))
        {
            findings.Add("Scenario never entered MiniVentilation.");
        }

        if (!modes.Contains(VentilationMode.TransitionalVentilation))
        {
            findings.Add("Scenario never entered TransitionalVentilation.");
        }

        if (!modes.Contains(VentilationMode.LongitudinalVentilation))
        {
            findings.Add("Scenario never entered LongitudinalVentilation.");
        }

        logs.Add($"Visited desired modes: {string.Join(" -> ", ticks.Select(item => item.DesiredMode))}");
        logs.Add($"Visited applied modes: {string.Join(" -> ", ticks.Select(item => item.Mode))}");
        logs.Add($"Visited requested levels: {string.Join(" -> ", ticks.Select(item => item.RequestedLevel ?? "-"))}");
        logs.Add($"Visited applied levels: {string.Join(" -> ", ticks.Select(item => item.Level ?? "-"))}");
        if (findings.Count > 0)
        {
            logs.Add("Findings:");
            foreach (var finding in findings)
            {
                logs.Add($"  - {finding}");
            }
        }
        else
        {
            logs.Add("All validation checks passed.");
        }
    }

    private static string FormatTick(int step, EnvironmentControlTickResult tick)
    {
        var cycle = tick.CurrentCycle;
        var builder = new StringBuilder();
        builder.Append($"[{step:00}] t={tick.Timestamp:HH:mm:ss}");
        builder.Append($", indoor={tick.InputFrame.IndoorAvgTemp:0.##}");
        builder.Append($", desiredMode={tick.DesiredMode}");
        builder.Append($", appliedMode={tick.Mode}");
        builder.Append($", requestedLevel={tick.RequestedLevel ?? "-"}");
        builder.Append($", appliedLevel={tick.Level ?? "-"}");
        builder.Append($", demand={tick.DemandAirVolume:0.##}");
        builder.Append($", planned={tick.PlannedAirVolume:0.##}");
        builder.Append($", phase={tick.ExecutionPhase}");
        if (tick.DesiredMode != tick.Mode || !string.Equals(tick.RequestedLevel, tick.Level, StringComparison.Ordinal))
        {
            builder.Append(", transitionDelay=yes");
        }

        if (cycle is not null)
        {
            builder.Append($", cycle=#{cycle.CycleSequence}");
            builder.Append($"[{cycle.StartTime:HH:mm:ss}-{cycle.EndTime:HH:mm:ss}]");
            builder.Append($", frozen={cycle.IsFrozen}");
            builder.Append($", inlet={cycle.AirInletOpeningPercent:0.##}%");
            builder.Append($", freq={cycle.VariableFanFrequency}Hz");
            builder.Append($", fanOpen={cycle.FanOpenDurationSeconds}s");
            builder.Append($", alternate={cycle.AlternateRunCount}");
        }

        return builder.ToString();
    }

    private static string FormatInCycleAdjustmentTick(int step, EnvironmentControlTickResult tick)
    {
        var cycle = tick.CurrentCycle;
        var adjustment = cycle?.WasAdjustedInCycle == true
            ? cycle.InCycleAdjustmentSummary ?? "adjusted"
            : "-";

        return $"[{step:000}] {tick.Timestamp:HH:mm:ss} mode={tick.Mode} level={tick.Level ?? "-"} req={tick.RequestedLevel ?? "-"} " +
               $"phase={tick.ExecutionPhase} demand={FormatNumber(tick.DemandAirVolume)} planned={FormatNumber(tick.PlannedAirVolume)} " +
               $"cycle=#{cycle?.CycleSequence.ToString() ?? "-"} open={cycle?.FanOpenDurationSeconds.ToString() ?? "-"} " +
               $"end={cycle?.EndTime.ToString("HH:mm:ss") ?? "-"} adjusted={adjustment}";
    }

    private static string FormatCommand(ControlCommand command) =>
        $"{command.Timestamp:HH:mm:ss}:{command.EquipmentType}/{command.EquipmentId}/{command.CommandType}/{(command.Value?.ToString("0.##") ?? "-")}{command.Unit}";

    private static string FormatNumber(double? value) =>
        value is null ? "-" : value.Value.ToString("0.##");

    private static double Interpolate(double start, double end, int count, int index)
    {
        if (count <= 1)
        {
            return start;
        }

        var ratio = index / (double)(count - 1);
        return start + ((end - start) * ratio);
    }

    private static bool IsSustainFan(FanUnitConfiguration fan) =>
        ContainsMode(fan.OperatingMode, "sustain")
        || ContainsMode(fan.OperatingMode, "always")
        || ContainsMode(fan.OperatingMode, "常开");

    private static bool IsAlternateFan(FanUnitConfiguration fan) =>
        ContainsMode(fan.OperatingMode, "alternate")
        || ContainsMode(fan.OperatingMode, "alternately")
        || ContainsMode(fan.OperatingMode, "alternating")
        || ContainsMode(fan.OperatingMode, "交替");

    private static bool IsCirculateFan(FanUnitConfiguration fan) =>
        ContainsMode(fan.OperatingMode, "circulate")
        || ContainsMode(fan.OperatingMode, "cycling")
        || ContainsMode(fan.OperatingMode, "循环");

    private static bool IsCloseFan(FanUnitConfiguration fan) =>
        ContainsMode(fan.OperatingMode, "close")
        || ContainsMode(fan.OperatingMode, "关闭");

    private static bool ContainsMode(string? value, string token) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Contains(token, StringComparison.OrdinalIgnoreCase);
}

public sealed class VentilationScenarioVerificationResult
{
    public required IReadOnlyList<string> Logs { get; init; }
    public required IReadOnlyList<string> Findings { get; init; }
    public required bool Passed { get; init; }
}
