namespace Awing.EnvironmentControl.Ecs.Core.Models;

public sealed class EcsSimulationResult
{
    public required string ScenarioName { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public required IReadOnlyList<EcsSimulationSample> Samples { get; init; }
    public required IReadOnlyList<EcsSimulationEvent> Events { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public double PeakIndoorTemperature => Samples.Count == 0 ? 0 : Samples.Max(sample => sample.IndoorTemperature);
    public double PeakDemandAirVolume => Samples.Count == 0 ? 0 : Samples.Max(sample => sample.DemandAirVolume ?? 0);
}

public sealed class EcsSimulationSample
{
    public required DateTimeOffset Timestamp { get; init; }
    public TimeSpan Elapsed { get; init; }
    public double IndoorTemperature { get; init; }
    public double OutdoorTemperature { get; init; }
    public double Humidity { get; init; }
    public int Co2 { get; init; }
    public int Nh3 { get; init; }
    public double Pressure { get; init; }
    public double MinimumAirVolume { get; init; }
    public double TemperatureAirVolume { get; init; }
    public double GasAirVolume { get; init; }
    public double HumidityAirVolume { get; init; }
    public double? DemandAirVolume { get; init; }
    public double SmoothAirVolume { get; init; }
    public double? PlannedAirVolume { get; init; }
    public double MaxAirVolumeLimit { get; init; }
    public double? AirInletOpeningPercent { get; init; }
    public double TargetPressure { get; init; }
    public int VariableFanFrequency { get; init; }
    public double VariableAirVolume { get; init; }
    public int FanOpenDurationSeconds { get; init; }
    public int AlternateRunCount { get; init; }
    public int CycleSequence { get; init; }
    public DateTimeOffset CycleStartTime { get; init; }
    public DateTimeOffset CycleEndTime { get; init; }
    public double ExecutedCycleVolume { get; init; }
    public double RequiredCycleVolume { get; init; }
    public double RemainingRequiredVolume { get; init; }
    public double RemainingOnSeconds { get; init; }
    public string RequestedLevel { get; init; } = string.Empty;
    public string DynamicLevelAction { get; init; } = string.Empty;
    public IReadOnlyList<EcsCycleSegment> Segments { get; init; } = Array.Empty<EcsCycleSegment>();
    public IReadOnlyList<EcsEquipmentState> EquipmentStates { get; init; } = Array.Empty<EcsEquipmentState>();
    public string Mode { get; init; } = string.Empty;
    public string Level { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
}
