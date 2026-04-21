using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Ecs.Core.Models;

public sealed class EcsScenarioDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = string.Empty;
    public TimeSpan Duration { get; init; } = TimeSpan.FromHours(2);
    public TimeSpan StepInterval { get; init; } = TimeSpan.FromSeconds(5);
    public int? DayAgeOverride { get; init; }
    public int? QuantityOverride { get; init; }
    public double InitialIndoorTemperature { get; init; } = 24;
    public double InitialHumidity { get; init; } = 70;
    public int InitialCo2 { get; init; } = 2800;
    public int InitialNh3 { get; init; }
    public double InitialPressure { get; init; } = 18;
    public Func<TimeSpan, double> OutdoorTemperature { get; init; } = static _ => 18;
    public Func<TimeSpan, double> OutdoorHumidity { get; init; } = static _ => 65;
    public Func<TimeSpan, double> BirdHeatGain { get; init; } = static _ => 0.7;
    public Func<TimeSpan, double> MoistureGain { get; init; } = static _ => 0.5;
    public Func<TimeSpan, double> Co2Gain { get; init; } = static _ => 55;
    public Func<TimeSpan, double> Nh3Gain { get; init; } = static _ => 0.4;
    public Func<TimeSpan, double> SolarGain { get; init; } = static _ => 0;
    public bool AllowLongitudinalVentilation { get; init; } = true;
    public bool AllowDehumidification { get; init; } = true;
    public bool IsDaytime { get; init; } = true;
    public bool HeatingActive { get; init; }
    public EnvironmentControlPlannerOptions PlannerOptions { get; init; } = new()
    {
        PlanningCycleCount = 6,
        FreezeLeadTime = TimeSpan.FromSeconds(20),
        AirInletLeadTime = TimeSpan.FromSeconds(5)
    };
}
