using LiteDB;

namespace Awing.EnvironmentControl.Domain.Models;

public sealed class EnvironmentControlConfiguration
{
    public required BreedingInformationConfiguration Breeding { get; init; }
    public required VentilationBusinessConfiguration Ventilation { get; init; }
    public required IReadOnlyList<FanUnitSettingsGroupConfiguration> FanUnitSettings { get; init; }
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
}

public sealed class FanUnitSettingsGroupConfiguration
{
    public string? Name { get; init; }
    public int TotalAirVolume { get; init; }
    public IReadOnlyList<FanUnitSettingSlotConfiguration> FanSettings { get; init; } = Array.Empty<FanUnitSettingSlotConfiguration>();
}

public sealed class FanUnitSettingSlotConfiguration
{
    public string? Name { get; init; }
    public FanUnitInfoConfiguration? FanInfo { get; init; }
}

public sealed class FanUnitInfoConfiguration
{
    public string? Code { get; init; }
    public string? Name { get; init; }
    public int AirVolume { get; init; }
}

public sealed class VentilationStrategyConfiguration
{
    [BsonField("VentilationOperatingModeCycle")]
    public required VentilationOperatingModeCycle OperatingModeCycle { get; init; }

    [BsonField("MiniVentilationStrategy")]
    public required MiniVentilationStrategy MiniVentilation { get; init; }

    [BsonField("TransitionalVentilationStrategy")]
    public required TransitionalVentilationStrategy TransitionalVentilation { get; init; }

    [BsonField("LongitudinalVentilationStrategy")]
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
    public int MinVariation { get; init; }
    public int MaxVariation { get; init; }
}

public sealed class TransitionalVentilationStrategy
{
    public bool AutoAdjust { get; init; }
    public int AlternateRunNum { get; init; }
    public int MinVariation { get; init; }
    public int MaxVariation { get; init; }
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

    [BsonField("TVPressureInH2OConfig")]
    public required TransitionalNegativePressureConfiguration Transitional { get; init; }

    [BsonField("LVPressureInH2OConfig")]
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
    public int MiniVentilationQuantityRect { get; init; }
    public double ComfortTemperatureRect { get; init; }
    public int TranVentMinValueRect { get; init; }
    public int TranVentMaxValueRect { get; init; }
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
    public int DisposeHumidityAirVolumeAdd { get; init; }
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
    public int ExceedUpperLimitAirVolumeAdd { get; init; }
    public double? LowerLimitDeviation { get; init; }
    public int? UnderUpperLimitAirVolumeReduce { get; init; }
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
    public int LevelAirVolume { get; init; }
    public double StartTempDeviation { get; init; }
    public IReadOnlyList<FanUnitConfiguration> VenFanUnitList { get; init; } = Array.Empty<FanUnitConfiguration>();
    public IReadOnlyList<VariableFanUnitConfiguration> VariableFanUnitList { get; init; } = Array.Empty<VariableFanUnitConfiguration>();
}

public sealed class FanUnitConfiguration
{
    public string? Name { get; init; }
    public int TotalAirVolume { get; init; }
    public string? OperatingMode { get; init; }
}

public sealed class VariableFanUnitConfiguration
{
    public string? Name { get; init; }
    public string? ModelName { get; init; }
    public int OpenFrequency { get; init; }
}

public sealed class DayAgeVentilationCurveEntry
{
    public int DayAge { get; init; }
    public int TranVentMinValue { get; init; }
    public int TranVentMaxValue { get; init; }
    public int MaxValueLimit { get; init; }
    public int LongVentLevelLimit { get; init; }
}

public sealed class DayAgeRespiratoryCurveEntry
{
    public int DayAge { get; init; }

    [BsonField("List")]
    public IReadOnlyList<OutdoorRespiratoryPoint> Points { get; init; } = Array.Empty<OutdoorRespiratoryPoint>();
}

public sealed class OutdoorRespiratoryPoint
{
    public int OutdoorTemp { get; init; }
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
    public int CO2UpperLimit { get; init; }
    public int CO2LowerLimit { get; init; }
    public int NH3UpperLimit { get; init; }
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
    public int? ResolvedTranVentMinValue { get; init; }
    public int? ResolvedTranVentMaxValue { get; init; }
    public double? ResolvedMinVentilationBase { get; init; }
    public int? ResolvedCO2UpperLimit { get; init; }
    public int? ResolvedCO2LowerLimit { get; init; }
    public int? ResolvedNH3UpperLimit { get; init; }
    public double? ResolvedTargetHumidity { get; init; }
}

public sealed class EnvironmentControlComputationResult
{
    public required ResolvedVentilationProfile VentilationProfile { get; init; }
    public required EnvironmentControlScenario Scenario { get; init; }
    public required IReadOnlyList<ResolvedValueDescriptor> Values { get; init; }
}

public sealed class ResolvedValueDescriptor
{
    public required string Key { get; init; }
    public required string Category { get; init; }
    public required string Name { get; init; }
    public required string Value { get; init; }
    public IReadOnlyList<ResolvedValueItemDescriptor> ValueItems { get; init; } = Array.Empty<ResolvedValueItemDescriptor>();
    public string? Unit { get; init; }
    public required string Formula { get; init; }
    public required string Source { get; init; }
    public required string FunctionName { get; init; }
    public string? Notes { get; init; }
}

public sealed class ResolvedValueItemDescriptor
{
    public required string Name { get; init; }
    public required string Value { get; init; }
}

public sealed class StirringFanBusinessConfiguration
{
    public int MinRunTime { get; init; }

    [BsonField("StirringFanConfigList")]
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
    public int StartAirVolume { get; init; }
    public int StopAirVolume { get; init; }
    public bool NormallyOpen { get; init; }
}
