using System.Text;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Runtime.Context;
using Awing.EnvironmentControl.Infrastructure;
using Awing.EnvironmentControl.Validation.Models;
using Awing.EnvironmentControl.Validation.Services;

var workspaceRoot = ResolveWorkspaceRoot();
var databasePath = Path.Combine(workspaceRoot, "AwingIoT.db");
var repository = new EnvironmentControlConfigurationRepository();
var configuration = repository.Load(databasePath);
var comparisonService = new ParallelControllerComparisonService();

var scenarios = new[]
{
    BuildDefaultWorkbenchScenario(configuration),
    BuildMinimumToLongitudinalScenario(configuration)
};

var output = new StringBuilder();
output.AppendLine($"Workspace: {workspaceRoot}");
output.AppendLine($"Database: {databasePath}");
output.AppendLine($"GeneratedAt: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
output.AppendLine();

foreach (var scenario in scenarios)
{
    var result = scenario.Run(comparisonService, configuration);
    WriteScenarioReport(output, scenario.Name, configuration, result);
}

var outputDirectory = Path.Combine(workspaceRoot, "TestResults");
Directory.CreateDirectory(outputDirectory);
var outputPath = Path.Combine(outputDirectory, $"comparison-runner-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.log");
File.WriteAllText(outputPath, output.ToString(), Encoding.UTF8);

Console.OutputEncoding = Encoding.UTF8;
Console.WriteLine(output.ToString());
Console.WriteLine($"Saved report: {outputPath}");

static string ResolveWorkspaceRoot()
{
    var current = new DirectoryInfo(AppContext.BaseDirectory);
    while (current is not null)
    {
        if (File.Exists(Path.Combine(current.FullName, "AwingIoT.db")))
        {
            return current.FullName;
        }

        current = current.Parent;
    }

    throw new DirectoryNotFoundException("Unable to locate workspace root containing AwingIoT.db.");
}

static ScenarioDefinition BuildDefaultWorkbenchScenario(EnvironmentControlConfiguration configuration)
{
    var scenario = EnvironmentControlScenarioFactory.CreateDefault(configuration);
    var simulationOptions = new EnvironmentSimulationOptions
    {
        StartTime = DateTimeOffset.Parse("2026-04-20T09:00:00+08:00"),
        SimulationStep = TimeSpan.FromSeconds(5),
        PlaybackSpeed = 20,
        PlanningCycleCount = 6,
        FreezeLeadTime = TimeSpan.FromSeconds(15),
        AirInletLeadTime = TimeSpan.FromSeconds(5),
        MaxHistoryEntries = 720
    };

    return new ScenarioDefinition(
        "DefaultWorkbench",
        $"default scenario: indoor={scenario.IndoorAverageTemperature:0.##}, outdoor={scenario.OutdoorTemperature:0.##}, humidity={scenario.IndoorHumidity:0.##}, co2={scenario.CO2}, nh3={scenario.NH3}",
        comparer => comparer.CompareScenario(
            configuration,
            scenario,
            EnvironmentSimulationSignalProfile.Empty,
            simulationOptions,
            tickCount: 24));
}

static ScenarioDefinition BuildMinimumToLongitudinalScenario(EnvironmentControlConfiguration configuration)
{
    var startTime = DateTimeOffset.Parse("2026-04-20T10:00:00+08:00");
    var contextResolver = new ContextResolver();
    var snapshot = new EnvironmentControlSnapshot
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

    var context = contextResolver.Resolve(configuration, snapshot);
    var comfort = context.ComfortTemperature ?? 24;
    var startLong = context.StartLongWindTemperature ?? comfort + 4;
    var outdoorThreshold = (context.LongitudinalLevelLimitTemperature ?? comfort)
        + configuration.Ventilation.Strategy.LongitudinalVentilation.OutLowTempLimitDeviation;
    var outdoor = outdoorThreshold + 2;
    var endIndoor = startLong + 5;
    var tickCount = 16;
    var stepSeconds = 120;
    var inputs = new List<EnvironmentControlInputFrame>(tickCount);
    var timestamp = startTime;

    for (var step = 0; step < tickCount; step++)
    {
        var ratio = tickCount <= 1 ? 0 : step / (double)(tickCount - 1);
        var indoor = (comfort - 1) + ((endIndoor - (comfort - 1)) * ratio);

        inputs.Add(new EnvironmentControlInputFrame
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
        });

        timestamp = timestamp.AddSeconds(stepSeconds);
    }

    var plannerOptions = new EnvironmentControlPlannerOptions
    {
        PlanningCycleCount = 4,
        FreezeLeadTime = TimeSpan.FromSeconds(15),
        AirInletLeadTime = TimeSpan.FromSeconds(5)
    };

    return new ScenarioDefinition(
        "MinimumToLongitudinalRamp",
        $"ramp indoor from {comfort - 1:0.##} to {endIndoor:0.##}, outdoor={outdoor:0.##}, wind>{configuration.Ventilation.Strategy.LongitudinalVentilation.MinWindSpeedLimit:0.##}",
        comparer => comparer.CompareInputSequence(configuration, inputs, plannerOptions));
}

static void WriteScenarioReport(StringBuilder output, string scenarioName, EnvironmentControlConfiguration configuration, ScenarioRunResult run)
{
    output.AppendLine($"=== {scenarioName} ===");
    output.AppendLine(run.Description);
    output.AppendLine($"Ticks: {run.Result.TickComparisons.Count}");
    output.AppendLine($"Differences: {run.Result.Differences.Count}");
    output.AppendLine($"Passed: {run.Result.Passed}");
    output.AppendLine();

    var grouped = run.Result.Differences
        .GroupBy(item => $"{item.Category}.{item.Field}")
        .OrderByDescending(group => group.Count())
        .ThenBy(group => group.Key, StringComparer.Ordinal)
        .ToList();

    output.AppendLine("Top difference groups:");
    foreach (var group in grouped.Take(12))
    {
        output.AppendLine($"  {group.Key}: {group.Count()}");
    }

    var materialDifferences = run.Result.Differences
        .Where(IsMaterialDifference)
        .ToList();
    var narrativeDifferences = run.Result.Differences
        .Where(item => item.Category is "Narrative" or "Events")
        .ToList();

    output.AppendLine();
    output.AppendLine("Assessment:");
    if (materialDifferences.Count == 0)
    {
        output.AppendLine("  Core control outputs are aligned; remaining differences are mostly plan preview, events, or reason text.");
        output.AppendLine("  Provisional verdict: neither engine is functionally wrong on this scenario, but the state-machine presentation layer is not yet fully aligned.");
    }
    else
    {
        var materialGroups = materialDifferences
            .GroupBy(item => $"{item.Category}.{item.Field}")
            .OrderByDescending(group => group.Count())
            .ToList();
        output.AppendLine($"  Material differences exist: {materialDifferences.Count}.");
        output.AppendLine($"  Most frequent material fields: {string.Join(", ", materialGroups.Take(5).Select(group => $"{group.Key} x{group.Count()}"))}");
        output.AppendLine("  Provisional verdict: legacy engine is still the reference implementation; state-machine engine is likely wrong where material outputs diverge.");
    }

    if (narrativeDifferences.Count > 0)
    {
        output.AppendLine($"  Narrative/event-only differences: {narrativeDifferences.Count}.");
    }

    output.AppendLine();
    output.AppendLine("First differing ticks:");
    foreach (var tick in run.Result.TickComparisons.Where(item => item.HasDifferences).Take(5))
    {
        output.AppendLine($"  Tick {tick.Step:00} @ {tick.Timestamp:HH:mm:ss}");
        foreach (var difference in tick.Differences.Take(6))
        {
            output.AppendLine($"    {difference.Category}.{difference.Field}: legacy={difference.LegacyValue ?? "-"}, stateMachine={difference.StateMachineValue ?? "-"}");
        }
    }

    output.AppendLine();
    output.AppendLine("Legacy vs state-machine tick snapshots:");
    foreach (var tick in run.Result.TickComparisons.Where(item => item.HasDifferences).Take(3))
    {
        output.AppendLine($"  [{tick.Step:00}] legacy mode={tick.LegacyTick.Mode}, level={tick.LegacyTick.Level ?? "-"}, requested={tick.LegacyTick.RequestedLevel ?? "-"}, phase={tick.LegacyTick.ExecutionPhase}, demand={FormatNumber(tick.LegacyTick.DemandAirVolume)}, planned={FormatNumber(tick.LegacyTick.PlannedAirVolume)}");
        output.AppendLine($"       sm     mode={tick.StateMachineTick.Mode}, level={tick.StateMachineTick.Level ?? "-"}, requested={tick.StateMachineTick.RequestedLevel ?? "-"}, phase={tick.StateMachineTick.ExecutionPhase}, demand={FormatNumber(tick.StateMachineTick.DemandAirVolume)}, planned={FormatNumber(tick.StateMachineTick.PlannedAirVolume)}");
    }

    var firstMaterialTick = run.Result.TickComparisons.FirstOrDefault(item => item.Differences.Any(IsMaterialDifference));
    if (firstMaterialTick is not null && firstMaterialTick.LegacyTick.Mode == VentilationMode.TransitionalVentilation)
    {
        output.AppendLine();
        output.AppendLine("Transitional level ranges around first material difference:");
        var demand = firstMaterialTick.LegacyTick.DemandAirVolume ?? 0;
        foreach (var level in configuration.Ventilation.TransitionalLevels.OrderBy(item => item.Sort))
        {
            if (level.AirVolume.Count == 0)
            {
                continue;
            }

            var min = level.AirVolume.Min();
            var max = level.AirVolume.Max();
            var contains = demand >= min && demand <= max;
            var midpoint = (min + max) / 2.0;
            output.AppendLine($"  {level.LevelName}: range={min:0.##}-{max:0.##}, midpoint={midpoint:0.##}, containsDemand={contains}");
        }
    }

    output.AppendLine();
}

static bool IsMaterialDifference(ControllerDifference difference) =>
    difference.Category switch
    {
        "Decision" => true,
        "AirVolume" => true,
        "Cycle" => difference.Field.StartsWith("CurrentCycle.", StringComparison.Ordinal),
        _ => false
    };

static string FormatNumber(double? value) => value?.ToString("0.##") ?? "-";

sealed record ScenarioDefinition(
    string Name,
    string Description,
    Func<ParallelControllerComparisonService, ParallelControllerComparisonResult> Execute)
{
    public ScenarioRunResult Run(ParallelControllerComparisonService service, EnvironmentControlConfiguration _) =>
        new(Description, Execute(service));
}

sealed record ScenarioRunResult(
    string Description,
    ParallelControllerComparisonResult Result);
