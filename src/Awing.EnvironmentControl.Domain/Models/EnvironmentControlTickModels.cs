namespace Awing.EnvironmentControl.Domain.Models;

public enum EnvironmentControlEventType
{
    ModeChanged = 0,
    LevelChanged = 1,
    ExecutionPhaseChanged = 2,
    CycleFrozen = 3,
    CycleReplanned = 4,
    GasCorrectionTriggered = 5,
    DehumidificationTriggered = 6,
    AirInletActionScheduled = 7,
    FanActionScheduled = 8
}

public sealed class EnvironmentControlInputFrame
{
    public required DateTimeOffset Timestamp { get; init; }
    public DateTimeOffset? BatchStartTime { get; init; }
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

    public int EffectiveDayAge(EnvironmentControlConfiguration configuration)
    {
        if (DayAge is not null)
        {
            return DayAge.Value;
        }

        if (BatchStartTime is not null)
        {
            var elapsedDays = (Timestamp.Date - BatchStartTime.Value.Date).TotalDays;
            return Math.Max(1, (int)Math.Floor(elapsedDays) + 1);
        }

        return configuration.Breeding.DayAge;
    }

    public int EffectiveCurrentQuantity(EnvironmentControlConfiguration configuration) =>
        CurrentQuantity ?? configuration.Breeding.CurrentQuantity;

    public EnvironmentControlSnapshot ToSnapshot() =>
        new()
        {
            Timestamp = Timestamp,
            BatchStartTime = BatchStartTime,
            DayAge = DayAge,
            CurrentQuantity = CurrentQuantity,
            IndoorAvgTemp = IndoorAvgTemp,
            OutdoorTemp = OutdoorTemp,
            Humidity = Humidity,
            CO2 = CO2,
            NH3 = NH3,
            WindSpeed = WindSpeed,
            Pressure = Pressure,
            IsDaytime = IsDaytime,
            HeatingActive = HeatingActive,
            AllowDehumidification = AllowDehumidification,
            AllowLongitudinalVentilation = AllowLongitudinalVentilation,
            WetCurtainActive = WetCurtainActive,
            IndoorTemperatureSensorAvailable = IndoorTemperatureSensorAvailable,
            OutdoorTemperatureSensorAvailable = OutdoorTemperatureSensorAvailable,
            HumiditySensorAvailable = HumiditySensorAvailable,
            CO2SensorAvailable = CO2SensorAvailable,
            NH3SensorAvailable = NH3SensorAvailable,
            PressureSensorAvailable = PressureSensorAvailable
        };
}

public sealed class EnvironmentControlCycle
{
    public required Guid CycleId { get; init; }
    public int CycleSequence { get; init; }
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

public sealed class EnvironmentControlEvent
{
    public required DateTimeOffset Timestamp { get; init; }
    public required EnvironmentControlEventType Type { get; init; }
    public string? Label { get; init; }
    public string? Details { get; init; }
    public Guid? CycleId { get; init; }
    public int? CycleSequence { get; init; }
}

public sealed class EnvironmentControlState
{
    public VentilationMode? CurrentMode { get; init; }
    public string? CurrentLevel { get; init; }
    public VentilationExecutionPhase CurrentExecutionPhase { get; init; } = VentilationExecutionPhase.Holding;
    public int CurrentCycleSequence { get; init; }
    public DateTimeOffset? CurrentCycleStartTime { get; init; }
    public DateTimeOffset? CurrentCycleEndTime { get; init; }
    public TimeSpan FreezeLeadTime { get; init; } = TimeSpan.FromSeconds(15);
    public double? PreviousFinalDemandAirVolume { get; init; }
    public double? PreviousIndoorAverageTemperature { get; init; }
    public double CurrentAirInletOpeningPercent { get; init; }
    public int CurrentVariableFanFrequency { get; init; }
    public int CurrentAlternateSlot { get; init; }
    public int CurrentPlanRevision { get; init; }
    public DateTimeOffset? LastModeOrLevelChangeTimestamp { get; init; }
    public DateTimeOffset? LastAirVolumeChangeTimestamp { get; init; }
    public MiniVentilationTrendState? MiniTrend { get; init; }
    public VentilationAdjustmentTrendState? TranMiniAdjustmentTrend { get; init; }
    public VentilationAdjustmentTrendState? LongitudinalAdjustmentTrend { get; init; }
    public CrossModeTransitionState? CrossModeTransition { get; init; }
    public IReadOnlyList<EnvironmentControlCycle> PublishedCycles { get; init; } = Array.Empty<EnvironmentControlCycle>();
    public IReadOnlyList<EquipmentRunState> EquipmentStates { get; init; } = Array.Empty<EquipmentRunState>();

    public static EnvironmentControlState Empty { get; } = new();
}

public sealed class EnvironmentControlTickResult
{
    public required DateTimeOffset Timestamp { get; init; }
    public required EnvironmentControlInputFrame InputFrame { get; init; }
    public required EnvironmentControlState StateBefore { get; init; }
    public required EnvironmentControlState StateAfter { get; init; }
    public required ResolvedVentilationContext Context { get; init; }
    public required VentilationMode DesiredMode { get; init; }
    public required VentilationMode Mode { get; init; }
    public string? Level { get; init; }
    public string? RequestedLevel { get; init; }
    public required VentilationExecutionPhase ExecutionPhase { get; init; }
    public double? DemandAirVolume { get; init; }
    public double? PlannedAirVolume { get; init; }
    public EnvironmentControlCycle? CurrentCycle { get; init; }
    public IReadOnlyList<EnvironmentControlCycle> PlannedCycles { get; init; } = Array.Empty<EnvironmentControlCycle>();
    public IReadOnlyList<ControlCommand> Commands { get; init; } = Array.Empty<ControlCommand>();
    public IReadOnlyList<EnvironmentControlEvent> Events { get; init; } = Array.Empty<EnvironmentControlEvent>();
    public IReadOnlyList<string> TriggeredRules { get; init; } = Array.Empty<string>();
    public string? Reason { get; init; }
}
