namespace Awing.EnvironmentControl.Domain.Models;

public sealed class EnvironmentControlConfiguration
{
    public required BreedingInformationConfiguration Breeding { get; init; }
    public required VentilationBusinessConfiguration Ventilation { get; init; }
    public required StirringFanBusinessConfiguration StirringFan { get; init; }
}

public sealed class BreedingInformationConfiguration
{
    public string? BreedingMode { get; init; }
    public int Batch { get; init; }
    public bool BatchState { get; init; }
    public int DayAge { get; init; }
    public int CurrentQuantity { get; init; }
    public string? AnimalType { get; init; }
}

public sealed class VentilationBusinessConfiguration
{
    public required VentilationStrategyConfiguration Strategy { get; init; }
    public required NegativePressureConfiguration NegativePressure { get; init; }
    public required VentilationRectificationConfiguration Rectification { get; init; }
    public required DehumidificationBusinessConfiguration Dehumidification { get; init; }
    public required IReadOnlyList<GasRuleConfiguration> GasRules { get; init; }
    public required IReadOnlyList<TransitionalVentilationLevelConfiguration> TransitionalLevels { get; init; }
    public required IReadOnlyList<LongitudinalVentilationLevelConfiguration> LongitudinalLevels { get; init; }
    public required IReadOnlyList<DayAgeVentilationCurveEntry> DayAgeVentilationCurves { get; init; }
    public required IReadOnlyList<DayAgeRespiratoryCurveEntry> DayAgeRespiratoryCurves { get; init; }
    public required IReadOnlyList<DayAgeTemperatureCurveEntry> DayAgeTemperatureCurves { get; init; }
    public required IReadOnlyList<DayAgeWeatherCurveEntry> DayAgeWeatherCurves { get; init; }
    public required IReadOnlyList<DayAgeWeightCurveEntry> DayAgeWeightCurves { get; init; }
    public required ResolvedVentilationProfile ResolvedProfile { get; init; }
}

public sealed class VentilationStrategyConfiguration
{
    public required VentilationOperatingModeCycle OperatingModeCycle { get; init; }
    public required MiniVentilationStrategy MiniVentilation { get; init; }
    public required TransitionalVentilationStrategy TransitionalVentilation { get; init; }
    public required LongitudinalVentilationStrategy LongitudinalVentilation { get; init; }
    public required AirVolumeChangeLimitConfiguration AirVolumeChangeLimit { get; init; }
}

public sealed class VentilationOperatingModeCycle
{
    public string? VentOperatingMode { get; init; }
    public int TranMiniCycleTime { get; init; }
    public int LongCycleTime { get; init; }
    public bool AirInletSustainOpen { get; init; }
}

public sealed class MiniVentilationStrategy
{
    public bool AutoAdjust { get; init; }
    public double MinTempChange { get; init; }
    public double MinVariation { get; init; }
    public double MaxVariation { get; init; }
}

public sealed class TransitionalVentilationStrategy
{
    public bool AutoAdjust { get; init; }
    public int AlternateRunNum { get; init; }
    public double MinVariation { get; init; }
    public double MaxVariation { get; init; }
}

public sealed class LongitudinalVentilationStrategy
{
    public double ExitTempDeviation { get; init; }
    public double OutLowTempLimitDeviation { get; init; }
    public double LowIndoorAvgTemp { get; init; }
    public double MinWindSpeedLimit { get; init; }
}

public sealed class AirVolumeChangeLimitConfiguration
{
    public int FanUnitMinCloseTime { get; init; }
    public int FanUnitMinOpenTime { get; init; }
    public int UpgradeDelayTime { get; init; }
    public int DownGradeDelayTime { get; init; }
    public bool EnableNPAirVolume { get; init; }
}

public sealed class NegativePressureConfiguration
{
    public string? PressureUnit { get; init; }
    public required TransitionalNegativePressureConfiguration Transitional { get; init; }
    public required LongitudinalNegativePressureConfiguration Longitudinal { get; init; }
}

public sealed class TransitionalNegativePressureConfiguration
{
    public bool IsActive { get; init; }
    public double PressureHysteresis { get; init; }
    public int DelayTime { get; init; }
    public string? PerformanceMode { get; init; }
    public double LowTemp { get; init; }
    public double LowTempPressure { get; init; }
    public double HighTemp { get; init; }
    public double HighTempPressure { get; init; }
    public double LowTempDiff { get; init; }
    public double LowTempDiffPressure { get; init; }
    public double HighTempDiff { get; init; }
    public double HighTempDiffPressure { get; init; }
}

public sealed class LongitudinalNegativePressureConfiguration
{
    public bool IsActive { get; init; }
    public double PressureHysteresis { get; init; }
    public int DelayTime { get; init; }
    public double TargetPressure { get; init; }
}

public sealed class VentilationRectificationConfiguration
{
    public double MiniRespiratoryCapacityRect { get; init; }
    public double MiniVentilationQuantityRect { get; init; }
    public double ComfortTemperatureRect { get; init; }
    public double TranVentMinValueRect { get; init; }
    public double TranVentMaxValueRect { get; init; }
    public double StartLongWindTempDeviationRect { get; init; }
    public bool IsLongTerm { get; init; }
    public int RectificationDuration { get; init; }
    public DateTimeOffset? StartTime { get; init; }
}

public sealed class DehumidificationBusinessConfiguration
{
    public bool EnabledStatus { get; init; }
    public int StartDayAge { get; init; }
    public int StopDayAge { get; init; }
    public string? StartTime { get; init; }
    public string? StopTime { get; init; }
    public bool WHStopDisposeHumidity { get; init; }
    public bool UnderHeatStopDisposeHumidity { get; init; }
    public double StartDisposeHumidityDeviation { get; init; }
    public double StopDisposeHumidityDeviation { get; init; }
    public double DisposeHumidityAirVolumeAdd { get; init; }
    public bool NormallyOpen { get; init; }
}

public sealed class GasRuleConfiguration
{
    public string? GasType { get; init; }
    public int StartDayAge { get; init; }
    public int StopDayAge { get; init; }
    public string? StartTime { get; init; }
    public string? StopTime { get; init; }
    public double UpperLimitDeviation { get; init; }
    public double ExceedUpperLimitAirVolumeAdd { get; init; }
    public double? LowerLimitDeviation { get; init; }
    public double? UnderUpperLimitAirVolumeReduce { get; init; }
    public bool NormallyOpen { get; init; }
}

public sealed class TransitionalVentilationLevelConfiguration
{
    public int Sort { get; init; }
    public string? LevelName { get; init; }
    public IReadOnlyList<int> AirVolume { get; init; } = Array.Empty<int>();
    public int MinOpenDuration { get; init; }
    public IReadOnlyList<FanUnitConfiguration> FanUnitList { get; init; } = Array.Empty<FanUnitConfiguration>();
    public IReadOnlyList<VariableFanUnitConfiguration> VariableFanUnitList { get; init; } = Array.Empty<VariableFanUnitConfiguration>();
}

public sealed class LongitudinalVentilationLevelConfiguration
{
    public string? LevelName { get; init; }
    public double LevelAirVolume { get; init; }
    public double StartTempDeviation { get; init; }
    public IReadOnlyList<FanUnitConfiguration> VenFanUnitList { get; init; } = Array.Empty<FanUnitConfiguration>();
    public IReadOnlyList<VariableFanUnitConfiguration> VariableFanUnitList { get; init; } = Array.Empty<VariableFanUnitConfiguration>();
}

public sealed class FanUnitConfiguration
{
    public string? Name { get; init; }
    public double TotalAirVolume { get; init; }
    public string? OperatingMode { get; init; }
}

public sealed class VariableFanUnitConfiguration
{
    public string? Name { get; init; }
    public string? ModelName { get; init; }
    public double OpenFrequency { get; init; }
}

public sealed class DayAgeVentilationCurveEntry
{
    public int DayAge { get; init; }
    public double TranVentMinValue { get; init; }
    public double TranVentMaxValue { get; init; }
    public double MaxValueLimit { get; init; }
    public double LongVentLevelLimit { get; init; }
}

public sealed class DayAgeRespiratoryCurveEntry
{
    public int DayAge { get; init; }
    public IReadOnlyList<OutdoorRespiratoryPoint> Points { get; init; } = Array.Empty<OutdoorRespiratoryPoint>();
}

public sealed class OutdoorRespiratoryPoint
{
    public double OutdoorTemp { get; init; }
    public double TargetValue { get; init; }
}

public sealed class DayAgeTemperatureCurveEntry
{
    public int DayAge { get; init; }
    public double TargetTemperature { get; init; }
    public double ComfortTemperature { get; init; }
    public double LowAlarmTemperature { get; init; }
    public double UpperAlarmTemperature { get; init; }
    public double LongUpperAlarmTemperature { get; init; }
    public double StartHeatingTemperature { get; init; }
    public double StartLongWindTemperature { get; init; }
    public double StartRefrigerationTemperature { get; init; }
}

public sealed class DayAgeWeatherCurveEntry
{
    public int DayAge { get; init; }
    public double HumidityHeatCompCoefficient { get; init; }
    public double AirCoolingCompCoefficient { get; init; }
    public double CO2UpperLimit { get; init; }
    public double CO2LowerLimit { get; init; }
    public double NH3UpperLimit { get; init; }
    public double HeatStressIndex { get; init; }
    public double TargetHumidity { get; init; }
}

public sealed class DayAgeWeightCurveEntry
{
    public int DayAge { get; init; }
    public double Weight { get; init; }
}

public sealed class ResolvedVentilationProfile
{
    public int CurrentDayAge { get; init; }
    public int CurrentQuantity { get; init; }
    public DayAgeTemperatureCurveEntry? ActiveTemperatureCurve { get; init; }
    public DayAgeWeatherCurveEntry? ActiveWeatherCurve { get; init; }
    public DayAgeVentilationCurveEntry? ActiveVentilationCurve { get; init; }
    public DayAgeRespiratoryCurveEntry? ActiveRespiratoryCurve { get; init; }
    public DayAgeWeightCurveEntry? ActiveWeightCurve { get; init; }
    public double? ResolvedComfortTemperature { get; init; }
    public double? ResolvedStartLongWindTemperature { get; init; }
    public double? ResolvedTranVentMinValue { get; init; }
    public double? ResolvedTranVentMaxValue { get; init; }
    public double? ResolvedMinVentilationBase { get; init; }
    public double? ResolvedCO2UpperLimit { get; init; }
    public double? ResolvedCO2LowerLimit { get; init; }
    public double? ResolvedNH3UpperLimit { get; init; }
    public double? ResolvedTargetHumidity { get; init; }
}

public sealed class StirringFanBusinessConfiguration
{
    public int MinRunTime { get; init; }
    public IReadOnlyList<StirringFanItemConfiguration> Fans { get; init; } = Array.Empty<StirringFanItemConfiguration>();
}

public sealed class StirringFanItemConfiguration
{
    public string? Equipment { get; init; }
    public bool SpaceTimeFanSync { get; init; }
    public bool SpaceTimeFanAsync { get; init; }
    public bool HeatSync { get; init; }
    public bool Continue { get; init; }
    public bool RangeModel { get; init; }
    public bool RoomTempDiff { get; init; }
    public bool SensorsDiff { get; init; }
    public int MinSpeed { get; init; }
    public int MaxSpeed { get; init; }
    public int TempZone { get; init; }
    public int SpeedMinChange { get; init; }
    public int SpeedMaxChange { get; init; }
    public int StartDayAge { get; init; }
    public int StopDayAge { get; init; }
    public string? StartTime { get; init; }
    public string? StopTime { get; init; }
    public double StartAirVolume { get; init; }
    public double StopAirVolume { get; init; }
    public bool NormallyOpen { get; init; }
}
