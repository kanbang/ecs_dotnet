namespace Awing.EnvironmentControl.Domain.AIECCS.Models;

public sealed record VentilationDemand(
    double? TargetAirflowCubicMetersPerHour,
    double? MinimumAirflowCubicMetersPerHour,
    double? MaximumAirflowCubicMetersPerHour,
    double? MaxRampRateCubicMetersPerHourPerMinute,
    bool AllowPulseMode,
    TimeSpan? RecommendedPulseCycle,
    IReadOnlyList<string> AllowedModes,
    IReadOnlyList<string> Reasons);

public sealed record HeatingDemand(
    double? TargetHeatingPowerKw,
    bool Enabled,
    IReadOnlyList<string> Reasons);

public sealed record CoolingDemand(
    double? TargetCoolingPowerKw,
    bool Enabled,
    IReadOnlyList<string> Reasons);

public sealed record CoordinatedDemand(
    VentilationDemand Ventilation,
    HeatingDemand Heating,
    CoolingDemand Cooling,
    string PriorityMode,
    IReadOnlyList<string> CoordinationReasons);
