using Awing.EnvironmentControl.Domain.Services;

namespace Awing.EnvironmentControl.Domain.Models;

public enum VentilationMode
{
    MiniVentilation = 0,
    TransitionalVentilation = 1,
    LongitudinalVentilation = 2
}

public enum VentilationExecutionPhase
{
    Holding = 0,
    Upgrading = 1,
    Downgrading = 2,
    Stabilizing = 3
}

public enum ControlledEquipmentType
{
    AirInlet = 0,
    FixedFanGroup = 1,
    VariableFanGroup = 2,
    StirringFanGroup = 3
}

public enum ControlCommandType
{
    TurnOn = 0,
    TurnOff = 1,
    SetFrequency = 2,
    SetOpening = 3
}

public sealed class EnvironmentControlPlannerOptions
{
    public int PlanningCycleCount { get; init; } = 5;
    public TimeSpan FreezeLeadTime { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan AirInletLeadTime { get; init; } = TimeSpan.FromSeconds(5);
    public DayAgeSelectionMode CurveSelectionMode { get; init; } = DayAgeSelectionMode.LinearInterpolation;
}

public sealed class EnvironmentControlSnapshot
{
    public required DateTimeOffset Timestamp { get; init; }
    public int? DayAge { get; init; }
    public int? CurrentQuantity { get; init; }
    public double? IndoorAvgTemp { get; init; }
    public double? OutdoorTemp { get; init; }
    public double? Humidity { get; init; }
    public int? CO2 { get; init; }
    public int? NH3 { get; init; }
    public double? WindSpeed { get; init; }
    public double? Pressure { get; init; }
    public bool IsDaytime { get; init; }
    public bool HeatingActive { get; init; }
    public bool AllowDehumidification { get; init; } = true;
    public bool AllowLongitudinalVentilation { get; init; } = true;
    public bool WetCurtainActive { get; init; }
    public bool IndoorTemperatureSensorAvailable { get; init; } = true;
    public bool OutdoorTemperatureSensorAvailable { get; init; } = true;
    public bool HumiditySensorAvailable { get; init; } = true;
    public bool CO2SensorAvailable { get; init; } = true;
    public bool NH3SensorAvailable { get; init; } = true;
    public bool PressureSensorAvailable { get; init; } = true;

    public int EffectiveDayAge(EnvironmentControlConfiguration configuration) =>
        DayAge ?? configuration.Breeding.DayAge;

    public int EffectiveCurrentQuantity(EnvironmentControlConfiguration configuration) =>
        CurrentQuantity ?? configuration.Breeding.CurrentQuantity;
}

public sealed class EquipmentRunState
{
    public required string EquipmentId { get; init; }
    public TimeSpan AccumulatedOpenTime { get; init; }
    public TimeSpan AccumulatedCloseTime { get; init; }
}

public sealed class VentilationControlState
{
    public double? PreviousFinalDemandAirVolume { get; init; }
    public VentilationMode? CurrentMode { get; init; }
    public string? CurrentLevel { get; init; }
    public VentilationExecutionPhase CurrentExecutionPhase { get; init; } = VentilationExecutionPhase.Holding;
    public int CurrentVariableFanFrequency { get; init; }
    public double CurrentAirInletOpening { get; init; }
    public int CurrentAlternateSlot { get; init; }
    public int CurrentPlanRevision { get; init; }
    public IReadOnlyList<EquipmentRunState> EquipmentStates { get; init; } = Array.Empty<EquipmentRunState>();

    public static VentilationControlState Empty { get; } = new();
}

public sealed class ResolvedVentilationContext
{
    public int DayAge { get; init; }
    public int CurrentQuantity { get; init; }
    public DayAgeTemperatureCurveEntry? TemperatureCurve { get; init; }
    public DayAgeWeatherCurveEntry? WeatherCurve { get; init; }
    public DayAgeVentilationCurveEntry? VentilationCurve { get; init; }
    public DayAgeRespiratoryCurveEntry? RespiratoryCurve { get; init; }
    public OutdoorRespiratoryPoint? RespiratoryPoint { get; init; }
    public DayAgeWeightCurveEntry? WeightCurve { get; init; }
    public double? ComfortTemperature { get; init; }
    public double? StartLongWindTemperature { get; init; }
    public int? TransitionalMinAirVolume { get; init; }
    public int? TransitionalMaxAirVolume { get; init; }
    public int? MaxAirVolumeLimit { get; init; }
    public int? LongitudinalLevelLimitTemperature { get; init; }
    public double? MinimumVentilationBaseRaw { get; init; }
    public double? MinimumVentilationBase { get; init; }
    public int? CO2UpperLimit { get; init; }
    public int? CO2LowerLimit { get; init; }
    public int? NH3UpperLimit { get; init; }
    public double? TargetHumidity { get; init; }
}

public sealed class VentilationExecutionTarget
{
    public required VentilationMode Mode { get; init; }
    public string? LevelName { get; init; }
    public int CycleTimeSeconds { get; init; }
    public int MinimumOpenDurationSeconds { get; init; }
    public double SustainAirVolume { get; init; }
    public int VariableFanFrequency { get; init; }
    public int FanOpenDurationSeconds { get; init; }
    public int AlternateRunCount { get; init; }
    public double AirInletOpeningPercent { get; init; }
    public double PlannedAirVolume { get; init; }
    public TransitionalVentilationLevelConfiguration? TransitionalLevel { get; init; }
    public LongitudinalVentilationLevelConfiguration? LongitudinalLevel { get; init; }
}

public sealed class VentilationDecision
{
    public required VentilationMode Mode { get; init; }
    public double? BaseAirVolume { get; init; }
    public double? CorrectedAirVolume { get; init; }
    public double? FinalDemandAirVolume { get; init; }
    public string? TargetLevel { get; init; }
    public VentilationExecutionPhase ExecutionPhase { get; init; }
    public required string Reason { get; init; }
    public IReadOnlyList<string> TriggeredRules { get; init; } = Array.Empty<string>();
    public required VentilationExecutionTarget ExecutionTarget { get; init; }
}

public sealed class ControlCommand
{
    public required DateTimeOffset Timestamp { get; init; }
    public required ControlledEquipmentType EquipmentType { get; init; }
    public required string EquipmentId { get; init; }
    public required ControlCommandType CommandType { get; init; }
    public double? Value { get; init; }
    public string? Unit { get; init; }
    public string? Reason { get; init; }
    public required Guid CycleId { get; init; }
    public int CycleSequence { get; init; }
}

public sealed class VentilationCyclePlan
{
    public required Guid CycleId { get; init; }
    public int CycleSequence { get; init; }
    public int PlanRevision { get; init; }
    public DateTimeOffset StartTime { get; init; }
    public DateTimeOffset EndTime { get; init; }
    public bool IsFrozen { get; init; }
    public required VentilationMode Mode { get; init; }
    public string? Level { get; init; }
    public double TargetAirVolume { get; init; }
    public double PlannedAirVolume { get; init; }
    public int VariableFanFrequency { get; init; }
    public int FanOpenDurationSeconds { get; init; }
    public int AlternateRunCount { get; init; }
    public double AirInletOpeningPercent { get; init; }
    public IReadOnlyList<ControlCommand> Commands { get; init; } = Array.Empty<ControlCommand>();
}

public sealed class VentilationPlan
{
    public int PlanRevision { get; init; }
    public DateTimeOffset GeneratedAt { get; init; }
    public TimeSpan FreezeLeadTime { get; init; }
    public IReadOnlyList<VentilationCyclePlan> Cycles { get; init; } = Array.Empty<VentilationCyclePlan>();
}

public sealed class VentilationPlanningResult
{
    public required EnvironmentControlSnapshot Snapshot { get; init; }
    public required ResolvedVentilationContext Context { get; init; }
    public required VentilationDecision Decision { get; init; }
    public required VentilationPlan CandidatePlan { get; init; }
    public required VentilationPlan PublishedPlan { get; init; }
    public required VentilationControlState NextState { get; init; }
}
