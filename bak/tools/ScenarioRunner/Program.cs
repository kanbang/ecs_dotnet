using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Awing.EnvironmentControl.Domain.Models;
using Awing.EnvironmentControl.Domain.Services;
using Awing.EnvironmentControl.Infrastructure;

var root = args.Length > 0 ? args[0] : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
var databasePath = Path.Combine(root, "AwingIoT.db");

var repository = new EnvironmentControlConfigurationRepository();
var configuration = repository.Load(databasePath);
var controller = new EnvironmentController();
var contextResolver = new ContextResolver();

var startTime = new DateTimeOffset(2026, 4, 18, 8, 0, 0, TimeSpan.FromHours(8));
var baseSnapshot = new EnvironmentControlSnapshot
{
    Timestamp = startTime,
    DayAge = configuration.Breeding.DayAge,
    CurrentQuantity = configuration.Breeding.CurrentQuantity,
    IndoorAvgTemp = 25,
    OutdoorTemp = 28,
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

var context = contextResolver.Resolve(configuration, baseSnapshot);
var comfort = context.ComfortTemperature ?? 24;
var startLong = context.StartLongWindTemperature ?? comfort + 4;
var outdoor = startLong + configuration.Ventilation.Strategy.LongitudinalVentilation.OutLowTempLimitDeviation + 2;
var endIndoor = startLong + 5;

var options = new EnvironmentControlPlannerOptions
{
    PlanningCycleCount = 4,
    FreezeLeadTime = TimeSpan.FromSeconds(15),
    AirInletLeadTime = TimeSpan.FromSeconds(5)
};

var logs = new List<string>();
var findings = new List<string>();
var history = new List<EnvironmentControlTickResult>();
var state = EnvironmentControlState.Empty;
var timestamp = startTime;

logs.Add($"Scenario start={startTime:yyyy-MM-dd HH:mm:ss zzz}");
logs.Add($"TargetTemperature={context.TargetTemperature:0.###}, ComfortTemperature={comfort:0.###}, StartLongWindTemperature={startLong:0.###}, OutdoorTempUsed={outdoor:0.###}");

for (var step = 0; step < 16; step++)
{
    var indoor = Interpolate(comfort - 1, endIndoor, 16, step);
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

    var tick = controller.Tick(configuration, input, state, options);
    history.Add(tick);
    logs.Add(FormatTick(step, tick));
    Validate(configuration, history, tick, findings);
    state = tick.StateAfter;
    timestamp = tick.CurrentCycle?.EndTime ?? timestamp.AddSeconds(90);
}

logs.Add($"Visited desired modes: {string.Join(" -> ", history.Select(item => item.DesiredMode))}");
logs.Add($"Visited applied modes: {string.Join(" -> ", history.Select(item => item.Mode))}");
logs.Add($"Visited requested levels: {string.Join(" -> ", history.Select(item => item.RequestedLevel ?? "-"))}");
logs.Add($"Visited applied levels: {string.Join(" -> ", history.Select(item => item.Level ?? "-"))}");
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

foreach (var line in logs)
{
    Console.WriteLine(line);
}

Console.WriteLine();
Console.WriteLine(findings.Count == 0 ? "VERIFICATION PASSED" : "VERIFICATION FAILED");
Environment.ExitCode = findings.Count == 0 ? 0 : 1;

static double Interpolate(double start, double end, int count, int index)
{
    if (count <= 1)
    {
        return start;
    }

    var ratio = index / (double)(count - 1);
    return start + ((end - start) * ratio);
}

static string FormatTick(int step, EnvironmentControlTickResult tick)
{
    var cycle = tick.CurrentCycle;
    var transitionDelayed = tick.DesiredMode != tick.Mode || !string.Equals(tick.RequestedLevel, tick.Level, StringComparison.Ordinal);
    var commands = cycle?.Commands.Count == 0
        ? "(none)"
        : string.Join(" | ", cycle!.Commands.Select(FormatCommand));

    return $"[{step:00}] t={tick.Timestamp:HH:mm:ss}, indoor={tick.InputFrame.IndoorAvgTemp:0.##}, desiredMode={tick.DesiredMode}, appliedMode={tick.Mode}, requestedLevel={tick.RequestedLevel ?? "-"}, appliedLevel={tick.Level ?? "-"}, demand={tick.DemandAirVolume:0.##}, planned={tick.PlannedAirVolume:0.##}, phase={tick.ExecutionPhase}, transitionDelay={(transitionDelayed ? "yes" : "no")}, cycle={(cycle is null ? "-" : $"#{cycle.CycleSequence}[{cycle.StartTime:HH:mm:ss}-{cycle.EndTime:HH:mm:ss}] frozen={cycle.IsFrozen} inlet={cycle.AirInletOpeningPercent:0.##}% freq={cycle.VariableFanFrequency}Hz fanOpen={cycle.FanOpenDurationSeconds}s alt={cycle.AlternateRunCount}")}, commands={commands}";
}

static string FormatCommand(ControlCommand command) =>
    $"{command.Timestamp:HH:mm:ss}:{command.EquipmentType}/{command.EquipmentId}/{command.CommandType}/{(command.Value?.ToString("0.##") ?? "-")}{command.Unit}";

static void Validate(
    EnvironmentControlConfiguration configuration,
    IReadOnlyList<EnvironmentControlTickResult> history,
    EnvironmentControlTickResult current,
    ICollection<string> findings)
{
    if (history.Count < 2)
    {
        return;
    }

    var previous = history[^2];

    if (Math.Abs((int)current.Mode - (int)previous.Mode) > 1)
    {
        findings.Add($"Mode jumped too far at {current.Timestamp:HH:mm:ss}: {previous.Mode} -> {current.Mode}");
    }

    if (current.Mode == previous.Mode)
    {
        var step = ResolveLevelStep(configuration, current.Mode, previous.Level, current.Level);
        if (Math.Abs(step) > 1)
        {
            findings.Add($"Level jumped too far at {current.Timestamp:HH:mm:ss}: {previous.Level} -> {current.Level}");
        }
    }

    if (previous.PlannedAirVolume is not null && current.PlannedAirVolume is not null && previous.PlannedAirVolume > 0)
    {
        var ratio = Math.Abs(current.PlannedAirVolume.Value - previous.PlannedAirVolume.Value) / previous.PlannedAirVolume.Value;
        var maxVariation = previous.Mode == VentilationMode.MiniVentilation && current.Mode == VentilationMode.MiniVentilation
            ? configuration.Ventilation.Strategy.MiniVentilation.MaxVariation / 100.0
            : configuration.Ventilation.Strategy.TransitionalVentilation.MaxVariation / 100.0;
        if (ratio - maxVariation > 0.0001)
        {
            findings.Add($"Planned air volume exceeded variation at {current.Timestamp:HH:mm:ss}: {ratio:P1} > {maxVariation:P1}");
        }
    }

    var cycle = current.CurrentCycle;
    if (cycle is not null)
    {
        var airInletCommands = cycle.Commands.Where(item => item.EquipmentType == ControlledEquipmentType.AirInlet).ToList();
        var fanStartCommands = cycle.Commands
            .Where(item => item.EquipmentType != ControlledEquipmentType.AirInlet)
            .Where(item => item.CommandType == ControlCommandType.TurnOn || item.CommandType == ControlCommandType.SetFrequency)
            .ToList();

        if (airInletCommands.Count > 0 && fanStartCommands.Count > 0)
        {
            var inletTime = airInletCommands.Min(item => item.Timestamp);
            var fanTime = fanStartCommands.Min(item => item.Timestamp);
            if (cycle.AirInletOpeningPercent > previous.StateAfter.CurrentAirInletOpeningPercent && inletTime > fanTime)
            {
                findings.Add($"Upgrade air inlet acted later than fan at {cycle.StartTime:HH:mm:ss}");
            }

            if (cycle.AirInletOpeningPercent < previous.StateAfter.CurrentAirInletOpeningPercent && inletTime < fanTime)
            {
                findings.Add($"Downgrade air inlet acted earlier than fan at {cycle.StartTime:HH:mm:ss}");
            }
        }
    }
}

static int ResolveLevelStep(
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
        ? configuration.Ventilation.LongitudinalLevels.OrderBy(item => ExtractLevelIndex(item.LevelName)).Select(item => item.LevelName!).ToList()
        : configuration.Ventilation.TransitionalLevels.OrderBy(item => item.Sort).Select(item => item.LevelName!).ToList();

    var previousIndex = levels.IndexOf(previousLevel);
    var currentIndex = levels.IndexOf(currentLevel);
    return previousIndex < 0 || currentIndex < 0 ? 0 : currentIndex - previousIndex;
}

static int ExtractLevelIndex(string? levelName)
{
    if (string.IsNullOrWhiteSpace(levelName))
    {
        return 0;
    }

    var digits = new string(levelName.Where(char.IsDigit).ToArray());
    return int.TryParse(digits, out var value) ? value : 0;
}
