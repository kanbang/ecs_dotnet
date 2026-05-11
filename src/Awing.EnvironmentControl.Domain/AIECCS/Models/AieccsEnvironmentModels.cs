namespace Awing.EnvironmentControl.Domain.AIECCS.Models;

public sealed record AieccsCycleInput(
    DateTimeOffset Timestamp,
    SensorSnapshot Sensors,
    EquipmentStatusSnapshot Equipment,
    FlockSnapshot Flock,
    IReadOnlyDictionary<string, double>? DynamicParameters = null,
    AieccsControlParameters? ControlParameters = null);

public sealed record AieccsControlParameters(
    CoolingConstraintParameters CoolingConstraints)
{
    public static AieccsControlParameters Default { get; } = new(
        new CoolingConstraintParameters(
            MinimumEnabledHoldCycles: 3,
            WetPadHumiditySuppressionPercent: 85.0,
            WetPadMinimumInletOpeningPercent: 25.0,
            WetPadMinimumFanFrequencyPercent: 35.0));
}

public sealed record CoolingConstraintParameters(
    int MinimumEnabledHoldCycles,
    double WetPadHumiditySuppressionPercent,
    double WetPadMinimumInletOpeningPercent,
    double WetPadMinimumFanFrequencyPercent);

public sealed record SensorSnapshot(
    double? IndoorTemperatureC,
    double? IndoorHumidityPercent,
    double? OutdoorTemperatureC,
    double? OutdoorHumidityPercent,
    double? StaticPressurePa,
    double? AirSpeedMetersPerSecond,
    double? AmmoniaPpm,
    double? CarbonDioxidePpm);

public sealed record EquipmentStatusSnapshot(
    IReadOnlyList<FanStatusSnapshot> Fans,
    IReadOnlyList<InletStatusSnapshot> Inlets,
    bool HeatingEnabled,
    bool CoolingEnabled,
    bool WetPadEnabled);

public sealed record FanStatusSnapshot(
    string FanId,
    bool IsRunning,
    double? FrequencyPercent,
    DateTimeOffset? LastStateChangedAt);

public sealed record InletStatusSnapshot(
    string InletId,
    double? OpeningPercent);

public sealed record FlockSnapshot(
    int DayAge,
    int Quantity,
    double? AverageWeightKg = null);

public sealed record EstimatedEnvironmentState(
    DateTimeOffset Timestamp,
    double? IndoorTemperatureC,
    double? IndoorHumidityPercent,
    double? OutdoorTemperatureC,
    double? OutdoorHumidityPercent,
    double? StaticPressurePa,
    double? AirSpeedMetersPerSecond,
    double? AmmoniaPpm,
    double? CarbonDioxidePpm,
    StateQualityReport QualityReport);

public sealed record StateQualityReport(
    bool HasSensorFault,
    IReadOnlyList<string> Messages);

public sealed record PsychrometricState(
    double? AbsoluteHumidityGramsPerCubicMeter,
    double? DewPointC,
    double? EnthalpyKjPerKgDryAir);

public sealed record PerceivedTemperature(
    double? ValueC,
    string ModelVersion,
    IReadOnlyList<string> Contributors);

public sealed record ParameterEstimate(
    string ParameterName,
    double Value,
    double? Confidence,
    DateTimeOffset EstimatedAt,
    string Source);
