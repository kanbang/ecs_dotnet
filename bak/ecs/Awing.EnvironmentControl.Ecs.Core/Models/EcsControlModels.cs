using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Ecs.Core.Models;

public enum EcsVentilationMode
{
    Mini = 0,
    Transition = 1,
    Tunnel = 2
}

public sealed class EcsInputSnapshot
{
    public required DateTimeOffset Timestamp { get; init; }
    public int DayAge { get; init; }
    public int CurrentQuantity { get; init; }
    public double IndoorTemperature { get; init; }
    public double OutdoorTemperature { get; init; }
    public double Humidity { get; init; }
    public int CO2 { get; init; }
    public int NH3 { get; init; }
    public double Pressure { get; init; }
    public bool IsDaytime { get; init; }
    public bool HeatingActive { get; init; }
    public bool AllowDehumidification { get; init; }
    public bool AllowLongitudinalVentilation { get; init; }
}

public sealed class EcsControlState
{
    public DateTimeOffset? LastTimestamp { get; init; }
    public double? PreviousIndoorTemperature { get; init; }
    public int? PreviousCO2 { get; init; }
    public double PreviousDemandAirVolume { get; init; }
    public double PreviousSmoothAirVolume { get; init; }
    public EcsVentilationMode CurrentMode { get; init; } = EcsVentilationMode.Mini;
    public string? CurrentLevelName { get; init; }
    public DateTimeOffset? LastModeChangeAt { get; init; }
    public DateTimeOffset? LastLevelChangeAt { get; init; }
    public int CurrentCycleSequence { get; init; }
    public EcsCyclePlan? CurrentCycle { get; init; }
    public int CurrentAlternateSlot { get; init; }

    public static EcsControlState Empty { get; } = new();
}

public sealed class EcsCyclePlan
{
    public required Guid CycleId { get; init; }
    public int CycleSequence { get; init; }
    public DateTimeOffset StartTime { get; init; }
    public DateTimeOffset EndTime { get; init; }
    public required EcsVentilationMode Mode { get; init; }
    public string LevelName { get; init; } = "-";
    public double TargetAirVolume { get; init; }
    public double SmoothAirVolume { get; init; }
    public double PlannedAirVolume { get; init; }
    public double ExecutedVolume { get; init; }
    public double RequiredCycleVolume { get; init; }
    public double RemainingRequiredVolume { get; init; }
    public int VariableFanFrequency { get; init; }
    public double VariableAirVolume { get; init; }
    public int FanOpenDurationSeconds { get; init; }
    public int AlternateRunCount { get; init; }
    public double AirInletOpeningPercent { get; init; }
    public double TargetPressure { get; init; }
    public double RemainingOnSeconds { get; init; }
    public int AlternateStartSlot { get; init; }
    public string RequestedLevelName { get; init; } = "-";
    public string DynamicLevelAction { get; init; } = string.Empty;
    public IReadOnlyList<EcsCycleSegment> Segments { get; init; } = Array.Empty<EcsCycleSegment>();
    public IReadOnlyList<EcsEquipmentState> EquipmentStates { get; init; } = Array.Empty<EcsEquipmentState>();
}

public sealed class EcsCycleSegment
{
    public DateTimeOffset StartTime { get; init; }
    public DateTimeOffset EndTime { get; init; }
    public bool IsOn { get; init; }
}

public enum EcsEquipmentKind
{
    AirInlet = 0,
    SustainFan = 1,
    CirculateFan = 2,
    AlternateFan = 3,
    VariableFan = 4,
    ClosedFan = 5
}

public sealed class EcsEquipmentState
{
    public required EcsEquipmentKind Kind { get; init; }
    public string Name { get; init; } = string.Empty;
    public string GroupName { get; init; } = string.Empty;
    public bool IsEnabled { get; init; }
    public bool IsActive { get; init; }
    public bool IsSelected { get; init; }
    public double OutputPercent { get; init; }
    public double Capacity { get; init; }
    public string Detail { get; init; } = string.Empty;
    public int DisplayOrder { get; init; }
}

public sealed class EcsSimulationEvent
{
    public required DateTimeOffset Timestamp { get; init; }
    public required string Type { get; init; }
    public string Label { get; init; } = string.Empty;
    public string Details { get; init; } = string.Empty;
}

public sealed class EcsTickResult
{
    public required DateTimeOffset Timestamp { get; init; }
    public required EcsInputSnapshot Input { get; init; }
    public required EcsControlState StateBefore { get; init; }
    public required EcsControlState StateAfter { get; init; }
    public required EcsVentilationMode Mode { get; init; }
    public string LevelName { get; init; } = "-";
    public double MinimumAirVolume { get; init; }
    public double TemperatureAirVolume { get; init; }
    public double GasAirVolume { get; init; }
    public double HumidityAirVolume { get; init; }
    public double DemandAirVolume { get; init; }
    public double SmoothAirVolume { get; init; }
    public double PlannedAirVolume { get; init; }
    public double TargetPressure { get; init; }
    public double MaxAirVolumeLimit { get; init; }
    public EcsCyclePlan CurrentCycle { get; init; } = null!;
    public IReadOnlyList<EcsSimulationEvent> Events { get; init; } = Array.Empty<EcsSimulationEvent>();
    public string Reason { get; init; } = string.Empty;
    public EnvironmentControlPlannerOptions PlannerOptions { get; init; } = new();
}
