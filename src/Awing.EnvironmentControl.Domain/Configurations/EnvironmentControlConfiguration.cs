using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Configurations;
/// <summary>
/// Domain 使用的完整业务配置聚合根。
/// 它把养殖基础信息、通风规则、风机映射、曲线表和搅拌风机配置统一收口为一个只读对象图。
/// </summary>
public sealed class EnvironmentControlConfiguration
{
    public required BreedingInformationConfiguration Breeding { get; init; }
    public required VentilationBusinessConfiguration Ventilation { get; init; }
    public required IReadOnlyList<FanUnitSettingsGroupConfiguration> FanUnitSettings { get; init; }
    public required StirringFanBusinessConfiguration StirringFan { get; init; }
}
/// <summary>
/// 养殖批次与基础场景信息。
/// 这里的日龄、存栏等会作为缺省值，被运行时输入覆盖。
/// </summary>
public sealed class BreedingInformationConfiguration
{
    public string? BreedingMode { get; init; }
    public int Batch { get; init; }
    public bool BatchState { get; init; }
    public int DayAge { get; init; }
    public int CurrentQuantity { get; init; }
    public string? AnimalType { get; init; }
}
/// <summary>
/// 通风业务配置主对象。
/// 决策层绝大多数规则都会从这里继续深入到策略、修正、曲线和档位配置。
/// </summary>
public sealed class VentilationBusinessConfiguration
{
    public required VentilationStrategyConfiguration Strategy { get; init; }
    public required NegativePressureConfiguration NegativePressure { get; init; }
    public required VentilationRectificationConfiguration Rectification { get; init; }
    public required ApparentTemperatureCompensationConfiguration ApparentTemperatureCompensation { get; init; }
    public required DehumidificationBusinessConfiguration Dehumidification { get; init; }
    public required IReadOnlyList<GasRuleConfiguration> GasRules { get; init; }
    public required AirInletBusinessConfiguration AirInlet { get; init; }
    public required IReadOnlyList<TransitionalVentilationLevelConfiguration> TransitionalLevels { get; init; }
    public required IReadOnlyList<LongitudinalVentilationLevelConfiguration> LongitudinalLevels { get; init; }
    public required IReadOnlyList<VariableFanSettingsConfiguration> VariableFanSettings { get; init; }
    public required IReadOnlyList<FanModelAirVolumeContrastConfiguration> FanModelAirVolumeContrasts { get; init; }
    public required IReadOnlyList<VariableFanModelAirVolumeContrastConfiguration> VariableFanModelAirVolumeContrasts { get; init; }
    public required IReadOnlyList<DayAgeVentilationCurveEntry> DayAgeVentilationCurves { get; init; }
    public required IReadOnlyList<DayAgeRespiratoryCurveEntry> DayAgeRespiratoryCurves { get; init; }
    public required IReadOnlyList<DayAgeTemperatureCurveEntry> DayAgeTemperatureCurves { get; init; }
    public required IReadOnlyList<DayAgeWeatherCurveEntry> DayAgeWeatherCurves { get; init; }
    public required IReadOnlyList<DayAgeWeightCurveEntry> DayAgeWeightCurves { get; init; }
}
/// <summary>
/// 一组固定风机设置槽位。
/// 主要用于把现场设备组与其总风量能力整理成结构化配置，供审阅或后续映射使用。
/// </summary>
public sealed class FanUnitSettingsGroupConfiguration
{
    public string? Name { get; init; }
    public int TotalAirVolume { get; init; }
    public IReadOnlyList<FanUnitSettingSlotConfiguration> FanSettings { get; init; } = Array.Empty<FanUnitSettingSlotConfiguration>();
}
/// <summary>
/// 风机设置组中的单个槽位。
/// 一个槽位可以挂接一个具体风机信息对象。
/// </summary>
public sealed class FanUnitSettingSlotConfiguration
{
    public string? Name { get; init; }
    public FanUnitInfoConfiguration? FanInfo { get; init; }
}
/// <summary>
/// 单个风机的基础信息。
/// 这里描述的是设备静态能力，而不是某个周期内的运行命令。
/// </summary>
public sealed class FanUnitInfoConfiguration
{
    public string? Code { get; init; }
    public string? Name { get; init; }
    public int AirVolume { get; init; }
}
/// <summary>
/// 通风策略总览。
/// 包含最小/过渡/纵向三类模式的核心控制参数，以及风量变化约束。
/// </summary>
public sealed class VentilationStrategyConfiguration
{
    [ConfigField("VentilationOperatingModeCycle")]
    public required VentilationOperatingModeCycle OperatingModeCycle { get; init; }

    [ConfigField("MiniVentilationStrategy")]
    public required MiniVentilationStrategy MiniVentilation { get; init; }

    [ConfigField("TransitionalVentilationStrategy")]
    public required TransitionalVentilationStrategy TransitionalVentilation { get; init; }

    [ConfigField("LongitudinalVentilationStrategy")]
    public required LongitudinalVentilationStrategy LongitudinalVentilation { get; init; }

    public required AirVolumeChangeLimitConfiguration AirVolumeChangeLimit { get; init; }
}
/// <summary>
/// 通风模式的运行周期设置。
/// 控制各模式每个周期的时长，以及是否保持小窗开启等规划行为。
/// </summary>
public sealed class VentilationOperatingModeCycle
{
    public string? VentOperatingMode { get; init; }
    public int TranMiniCycleTime { get; init; }
    public int LongCycleTime { get; init; }
    public bool AirInletSustainOpen { get; init; }
    public int? PlanningHorizonCycles { get; init; }

    [ConfigIgnore]
    public VentilationOperatingModePolicy? OperatingModePolicy =>
        EnumParser.TryParseVentilationOperatingModePolicy(VentOperatingMode, out var value) ? value : null;
}
/// <summary>
/// 最小通风模式策略。
/// 控制最小通风下的温差触发门槛与单次允许调节比例。
/// </summary>
public sealed class MiniVentilationStrategy
{
    public bool AutoAdjust { get; init; }
    public double MinTempChange { get; init; }
    public int MinVariation { get; init; }
    public int MaxVariation { get; init; }
}
/// <summary>
/// 过渡通风模式策略。
/// 主要约束过渡档位下的交替台数与单次变化比例。
/// </summary>
public sealed class TransitionalVentilationStrategy
{
    public bool AutoAdjust { get; init; }
    public int AlternateRunNum { get; init; }
    public int MinVariation { get; init; }
    public int MaxVariation { get; init; }
}
/// <summary>
/// 纵向通风模式策略。
/// 包括退出回差、室外低温补偿、舍温下限和风速下限等进入/退出门槛。
/// </summary>
public sealed class LongitudinalVentilationStrategy
{
    public double ExitTempDeviation { get; init; }
    public double OutLowTempLimitDeviation { get; init; }
    public double LowIndoorAvgTemp { get; init; }
    public double MinWindSpeedLimit { get; init; }
}
/// <summary>
/// 风量变化约束。
/// 用于控制风量升级/降级的最小开关机时长、延时和负压风量能力开关。
/// </summary>
public sealed class AirVolumeChangeLimitConfiguration
{
    public int FanUnitMinCloseTime { get; init; }
    public int FanUnitMinOpenTime { get; init; }
    public int UpgradeDelayTime { get; init; }
    public int DownGradeDelayTime { get; init; }
    public bool EnableNPAirVolume { get; init; }
}
/// <summary>
/// 负压控制配置总览。
/// 分为过渡通风和纵向通风两套目标压力策略。
/// </summary>
public sealed class NegativePressureConfiguration
{
    public string? PressureUnit { get; init; }

    [ConfigField("TVPressureInH2OConfig")]
    public required TransitionalNegativePressureConfiguration Transitional { get; init; }

    [ConfigField("LVPressureInH2OConfig")]
    public required LongitudinalNegativePressureConfiguration Longitudinal { get; init; }
}
/// <summary>
/// 过渡通风负压配置。
/// 可按室外温度或内外温差插值得到目标负压。
/// </summary>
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
/// <summary>
/// 纵向通风负压配置。
/// 纵向模式下通常采用固定目标负压而非插值曲线。
/// </summary>
public sealed class LongitudinalNegativePressureConfiguration
{
    public bool IsActive { get; init; }
    public double PressureHysteresis { get; init; }
    public int DelayTime { get; init; }
    public double TargetPressure { get; init; }
}
/// <summary>
/// 各类风量修正量。
/// 它们不是原始曲线，而是叠加在曲线命中值上的业务校正。
/// </summary>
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
/// <summary>
/// 体感温度补偿总配置。
/// 当前按湿热补偿和空冷补偿两条业务分支组织。
/// </summary>
public sealed class ApparentTemperatureCompensationConfiguration
{
    [ConfigField("HumidityHeatCompConfig")]
    public required HumidityHeatCompensationConfiguration HumidityHeat { get; init; }

    [ConfigField("AirCooledCompConfig")]
    public required AirCoolingCompensationConfiguration AirCooling { get; init; }
}
/// <summary>
/// 湿热补偿配置。
/// 用于在高湿环境下对温控阈值做附加补偿。
/// </summary>
public sealed class HumidityHeatCompensationConfiguration
{
    public bool IsActive { get; init; }
    public int StartDayAge { get; init; }
    public int StopDayAge { get; init; }
    public string? StartTime { get; init; }
    public string? StopTime { get; init; }
    public double CompHumidityUpperLimit { get; init; }
    public double CompHumidityLowerLimit { get; init; }
    public double HumidityHysteresis { get; init; }
    public int ReactionTime { get; init; }
    public double MaxCompensationTemp { get; init; }
    public bool NormallyOpen { get; init; }
}
/// <summary>
/// 空冷补偿配置。
/// 控制空冷相关补偿在什么日龄、时间窗和通风模式下生效。
/// </summary>
public sealed class AirCoolingCompensationConfiguration
{
    public bool IsActive { get; init; }
    public bool IsTunnelVentilationActive { get; init; }
    public int StartDayAge { get; init; }
    public int StopDayAge { get; init; }
    public string? StartTime { get; init; }
    public string? StopTime { get; init; }
    public bool NormallyOpen { get; init; }
}
/// <summary>
/// 除湿配置。
/// 当湿度高于目标湿度一定偏差时，可按规则增加通风量进行除湿。
/// </summary>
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
/// <summary>
/// 单条气体修正规则。
/// 可对 CO2 或 NH3 在特定日龄和时间窗内触发加风/减风。
/// </summary>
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

    [ConfigIgnore]
    public GasKind? GasKind =>
        EnumParser.TryParseGasKind(GasType, out var value) ? value : null;
}
/// <summary>
/// 小窗业务配置。
/// 包含小窗设备静态参数、温差调节策略以及档位到小窗开度的映射。
/// </summary>
public sealed class AirInletBusinessConfiguration
{
    public required AirInletTempDiffAdjustConfiguration TempDiffAdjust { get; init; }
    public required IReadOnlyList<AirInletEquipmentConfiguration> Equipments { get; init; }
    public required IReadOnlyList<FanAirInletMappingConfiguration> LevelMappings { get; init; }
}
/// <summary>
/// 小窗温差调节配置。
/// 用于在目标负压之外，再根据温差附加调整小窗开度。
/// </summary>
public sealed class AirInletTempDiffAdjustConfiguration
{
    public bool IsActive { get; init; }
    public int Variation { get; init; }
    public int MaxVariation { get; init; }
    public double TempDiffHysteresis { get; init; }
    public int TempDiffHysteresisTime { get; init; }
    public double TempDiffMinValue { get; init; }
}
/// <summary>
/// 单个小窗设备的静态参数。
/// 这些参数描述结构尺寸、动作时间与机械补偿等，不直接表示当前命令。
/// </summary>
public sealed class AirInletEquipmentConfiguration
{
    public string? Name { get; init; }
    public int MaxOpeningAngle { get; init; }
    public int MinOpeningAngle { get; init; }
    public int OpenTime { get; init; }
    public int CloseTime { get; init; }
    public double SecondOpenAngle { get; init; }
    public double SecondCloseAngle { get; init; }
    public int PullRodCompensationRatio { get; init; }
    public int Quantity { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
    public string? AirInletMode { get; init; }
    public double MinOpeningAngleArea { get; init; }
    public double MaxOpeningAngleArea { get; init; }
    public bool IsActive { get; init; }
}
/// <summary>
/// 档位与小窗开度的映射关系。
/// 用于把模式/档位转换成可执行的小窗目标列表。
/// </summary>
public sealed class FanAirInletMappingConfiguration
{
    public int VentId { get; init; }
    public string? LevelName { get; init; }
    public string? VentilationMode { get; init; }

    [ConfigField("AirInletList")]
    public IReadOnlyList<AirInletOpeningItemConfiguration> AirInlets { get; init; } = Array.Empty<AirInletOpeningItemConfiguration>();

    [ConfigIgnore]
    public VentilationMode? ParsedVentilationMode =>
        EnumParser.TryParseVentilationMode(VentilationMode, out var value) ? value : null;
}
/// <summary>
/// 单个小窗在某条映射中的开度项。
/// </summary>
public sealed class AirInletOpeningItemConfiguration
{
    public string? Name { get; init; }
    public bool IsActive { get; init; }
    public int OpeningPercentage { get; init; }
    public string? AirInletMode { get; init; }
    public string? AirInletType { get; init; }
}
/// <summary>
/// 过渡通风档位定义。
/// 一个档位可以覆盖一个风量区间，并携带固定风机、变频风机和最小开机时长等执行信息。
/// </summary>
public sealed class TransitionalVentilationLevelConfiguration
{
    public int Sort { get; init; }
    public string? LevelName { get; init; }

    [ConfigField("AirVolume")]
    public IReadOnlyList<int> AirVolume { get; init; } = Array.Empty<int>();

    public int MinOpenDuration { get; init; }
    public IReadOnlyList<FanUnitConfiguration> FanUnitList { get; init; } = Array.Empty<FanUnitConfiguration>();
    public IReadOnlyList<VariableFanUnitConfiguration> VariableFanUnitList { get; init; } = Array.Empty<VariableFanUnitConfiguration>();

    [ConfigIgnore]
    public AirVolumeRangeConfiguration AirVolumeRange =>
        new()
        {
            Minimum = AirVolume.Count > 0 ? AirVolume.Min() : 0,
            Maximum = AirVolume.Count > 0 ? AirVolume.Max() : 0
        };
}
/// <summary>
/// 纵向通风档位定义。
/// 与过渡档位不同，它主要由温度偏差触发，并绑定纵向风机组合与目标风量。
/// </summary>
public sealed class LongitudinalVentilationLevelConfiguration
{
    public string? LevelName { get; init; }
    public int LevelAirVolume { get; init; }
    public double StartTempDeviation { get; init; }
    public IReadOnlyList<FanUnitConfiguration> VenFanUnitList { get; init; } = Array.Empty<FanUnitConfiguration>();
    public IReadOnlyList<VariableFanUnitConfiguration> VariableFanUnitList { get; init; } = Array.Empty<VariableFanUnitConfiguration>();
}
/// <summary>
/// 固定风机组配置。
/// 运行时会依据 OperatingMode 把它识别为常开、循环、交替或关闭区风机组。
/// </summary>
public sealed class FanUnitConfiguration
{
    public string? Name { get; init; }
    public int TotalAirVolume { get; init; }
    public string? OperatingMode { get; init; }

    [ConfigIgnore]
    public FanOperationMode? OperationMode =>
        EnumParser.TryParseFanOperationMode(OperatingMode, out var value) ? value : null;
}
/// <summary>
/// 变频风机组配置。
/// OpenFrequency 表示该组在档位配置中的基础开启频率参考值。
/// </summary>
public sealed class VariableFanUnitConfiguration
{
    public string? Name { get; init; }
    public string? ModelName { get; init; }
    public int OpenFrequency { get; init; }
}
/// <summary>
/// 变频风机型号设置。
/// 主要提供型号对应的最小/最大允许频率。
/// </summary>
public sealed class VariableFanSettingsConfiguration
{
    public string? Name { get; init; }
    public int MinOpenFrequency { get; init; }
    public int MaxOpenFrequency { get; init; }
    public string? ModelName { get; init; }
}
/// <summary>
/// 定频风机型号风量对照表。
/// 可按型号、负压查询风量能力。
/// </summary>
public sealed class FanModelAirVolumeContrastConfiguration
{
    public string? ModelName { get; init; }
    public int NegativePressure { get; init; }
    public int AirVolume { get; init; }
    public int NPAirVolume { get; init; }
}
/// <summary>
/// 变频风机型号风量对照表。
/// 相比定频风机，它额外受频率影响。
/// </summary>
public sealed class VariableFanModelAirVolumeContrastConfiguration
{
    public string? ModelName { get; init; }
    public int Frequency { get; init; }
    public int NegativePressure { get; init; }
    public int AirVolume { get; init; }
    public int NPAirVolume { get; init; }
}
/// <summary>
/// 风量区间对象。
/// 常用于把档位的离散风量列表压平成最小/最大范围。
/// </summary>
public sealed class AirVolumeRangeConfiguration
{
    public int Minimum { get; init; }
    public int Maximum { get; init; }
}
/// <summary>
/// 按日龄定义的通风量曲线点。
/// 控制过渡模式的最小/最大风量以及纵向档位上限。
/// </summary>
public sealed class DayAgeVentilationCurveEntry
{
    public int DayAge { get; init; }
    public int TranVentMinValue { get; init; }
    public int TranVentMaxValue { get; init; }
    public int MaxValueLimit { get; init; }
    public int LongVentLevelLimit { get; init; }
}
/// <summary>
/// 按日龄定义的呼吸量曲线。
/// 同一日龄下还需要继续按室外温度选点，才能得到目标呼吸量。
/// </summary>
public sealed class DayAgeRespiratoryCurveEntry
{
    public int DayAge { get; init; }

    [ConfigField("List")]
    public IReadOnlyList<OutdoorRespiratoryPoint> Points { get; init; } = Array.Empty<OutdoorRespiratoryPoint>();
}
/// <summary>
/// 呼吸量曲线中的单个室外温度点。
/// 表示在该室外温度下的单位体重目标呼吸量。
/// </summary>
public sealed class OutdoorRespiratoryPoint
{
    public int OutdoorTemp { get; init; }
    public double TargetValue { get; init; }
}
/// <summary>
/// 按日龄定义的目标温度与温差偏差曲线。
/// 审阅时要注意这里存的是“偏差”，不是已经解析好的绝对温度阈值。
/// </summary>
public sealed class DayAgeTemperatureCurveEntry
{
    private double _comfortTemperatureDeviation;
    private double _lowAlarmTemperatureDeviation;
    private double _upperAlarmTemperatureDeviation;
    private double _longUpperAlarmTemperatureDeviation;
    private double _startHeatingTemperatureDeviation;
    private double _startLongWindTemperatureDeviation;
    private double _startRefrigerationTemperatureDeviation;

    public int DayAge { get; init; }
    public double TargetTemperature { get; init; }

    [ConfigField("ComfortTemperature")]
    public double ComfortTemperatureDeviation
    {
        get => _comfortTemperatureDeviation;
        init => _comfortTemperatureDeviation = value;
    }

    [ConfigField("LowAlarmTemperature")]
    public double LowAlarmTemperatureDeviation
    {
        get => _lowAlarmTemperatureDeviation;
        init => _lowAlarmTemperatureDeviation = value;
    }

    [ConfigField("UpperAlarmTemperature")]
    public double UpperAlarmTemperatureDeviation
    {
        get => _upperAlarmTemperatureDeviation;
        init => _upperAlarmTemperatureDeviation = value;
    }

    [ConfigField("LongUpperAlarmTemperature")]
    public double LongUpperAlarmTemperatureDeviation
    {
        get => _longUpperAlarmTemperatureDeviation;
        init => _longUpperAlarmTemperatureDeviation = value;
    }

    [ConfigField("StartHeatingTemperature")]
    public double StartHeatingTemperatureDeviation
    {
        get => _startHeatingTemperatureDeviation;
        init => _startHeatingTemperatureDeviation = value;
    }

    [ConfigField("StartLongWindTemperature")]
    public double StartLongWindTemperatureDeviation
    {
        get => _startLongWindTemperatureDeviation;
        init => _startLongWindTemperatureDeviation = value;
    }

    [ConfigField("StartRefrigerationTemperature")]
    public double StartRefrigerationTemperatureDeviation
    {
        get => _startRefrigerationTemperatureDeviation;
        init => _startRefrigerationTemperatureDeviation = value;
    }

    [ConfigIgnore]
    [Obsolete("Use ComfortTemperatureDeviation. The reference config stores a deviation, not a resolved temperature.")]
    public double ComfortTemperature
    {
        get => _comfortTemperatureDeviation;
        init => _comfortTemperatureDeviation = value;
    }

    [ConfigIgnore]
    [Obsolete("Use LowAlarmTemperatureDeviation. The reference config stores a deviation, not a resolved temperature.")]
    public double LowAlarmTemperature
    {
        get => _lowAlarmTemperatureDeviation;
        init => _lowAlarmTemperatureDeviation = value;
    }

    [ConfigIgnore]
    [Obsolete("Use UpperAlarmTemperatureDeviation. The reference config stores a deviation, not a resolved temperature.")]
    public double UpperAlarmTemperature
    {
        get => _upperAlarmTemperatureDeviation;
        init => _upperAlarmTemperatureDeviation = value;
    }

    [ConfigIgnore]
    [Obsolete("Use LongUpperAlarmTemperatureDeviation. The reference config stores a deviation, not a resolved temperature.")]
    public double LongUpperAlarmTemperature
    {
        get => _longUpperAlarmTemperatureDeviation;
        init => _longUpperAlarmTemperatureDeviation = value;
    }

    [ConfigIgnore]
    [Obsolete("Use StartHeatingTemperatureDeviation. The reference config stores a deviation, not a resolved temperature.")]
    public double StartHeatingTemperature
    {
        get => _startHeatingTemperatureDeviation;
        init => _startHeatingTemperatureDeviation = value;
    }

    [ConfigIgnore]
    [Obsolete("Use StartLongWindTemperatureDeviation. The reference config stores a deviation, not a resolved temperature.")]
    public double StartLongWindTemperature
    {
        get => _startLongWindTemperatureDeviation;
        init => _startLongWindTemperatureDeviation = value;
    }

    [ConfigIgnore]
    [Obsolete("Use StartRefrigerationTemperatureDeviation. The reference config stores a deviation, not a resolved temperature.")]
    public double StartRefrigerationTemperature
    {
        get => _startRefrigerationTemperatureDeviation;
        init => _startRefrigerationTemperatureDeviation = value;
    }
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
/// <summary>
/// 按日龄定义的单只体重曲线点。
/// 用于把存栏数量换算成总活体重量。
/// </summary>
public sealed class DayAgeWeightCurveEntry
{
    public int DayAge { get; init; }
    public double Weight { get; init; }
}
/// <summary>
/// 解析后的通风画像。
/// 这是分析服务输出给 UI 的摘要对象，不直接参与运行时闭环控制。
/// </summary>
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
/// <summary>
/// 一次离线/工作台计算的完整结果。
/// 包括输入场景、解析画像以及按类别展开的值表。
/// </summary>
public sealed class EnvironmentControlComputationResult
{
    public required ResolvedVentilationProfile VentilationProfile { get; init; }
    public required EnvironmentControlInput Input { get; init; }
    public required IReadOnlyList<ResolvedValueDescriptor> Values { get; init; }

    [Obsolete("Use Input instead.")]
    public EnvironmentControlScenario Scenario =>
        new()
        {
            BatchStartTime = Input.BatchStartTime,
            OverrideDayAge = Input.DayAge,
            OverrideCurrentQuantity = Input.CurrentQuantity,
            OutdoorTemperature = Input.OutdoorTemp,
            IndoorAverageTemperature = Input.IndoorAvgTemp,
            IndoorHumidity = Input.Humidity,
            CO2 = Input.CO2,
            NH3 = Input.NH3,
            WindSpeed = Input.WindSpeed,
            Pressure = Input.Pressure,
            IsDaytime = Input.IsDaytime,
            HeatingActive = Input.HeatingActive,
            AllowDehumidification = Input.AllowDehumidification,
            AllowLongitudinalVentilation = Input.AllowLongitudinalVentilation,
            WetCurtainActive = Input.WetCurtainActive
        };
}
/// <summary>
/// 单个解析值描述项。
/// 供 UI 按“名称/值/公式/来源/函数/说明”维度展示。
/// </summary>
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
/// <summary>
/// 复杂值的子项描述。
/// 当某个值本身是对象或集合时，UI 可按键值对展开显示。
/// </summary>
public sealed class ResolvedValueItemDescriptor
{
    public required string Name { get; init; }
    public required string Value { get; init; }
}
/// <summary>
/// 搅拌风机业务配置。
/// 当前 Domain 主通风链路很少直接消费，但需要完整保留配置结构。
/// </summary>
public sealed class StirringFanBusinessConfiguration
{
    public int MinRunTime { get; init; }

    [ConfigField("StirringFanConfigList")]
    public IReadOnlyList<StirringFanItemConfiguration> Fans { get; init; } = Array.Empty<StirringFanItemConfiguration>();
}
/// <summary>
/// 单个搅拌风机配置项。
/// 描述它在时控、温控、联动与转速区间下的运行规则。
/// </summary>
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
/// <summary>
/// 通风运行方式策略枚举。
/// 用于把原始字符串配置归一化成 Domain 可识别的模式。
/// </summary>
public enum VentilationOperatingModePolicy
{
    Unknown = 0,
    Cycle = 1,
    Continuous = 2
}
/// <summary>
/// 气体类型枚举。
/// </summary>
public enum GasKind
{
    Unknown = 0,
    CO2 = 1,
    NH3 = 2
}
/// <summary>
/// 固定风机组运行方式枚举。
/// </summary>
public enum FanOperationMode
{
    Unknown = 0,
    Sustain = 1,
    Circulate = 2,
    Alternately = 3,
    Closed = 4
}
/// <summary>
/// 配置字符串到 Domain 枚举的统一解析器。
/// 用于兼容不同来源配置中的英文/中文别名。
/// </summary>
internal static class EnumParser
{
    public static bool TryParseVentilationOperatingModePolicy(string? value, out VentilationOperatingModePolicy policy)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "cycle":
            case "cyclic":
            case "periodic":
            case "循环":
                policy = VentilationOperatingModePolicy.Cycle;
                return true;
            case "continuous":
            case "sustain":
            case "持续":
            case "常开":
                policy = VentilationOperatingModePolicy.Continuous;
                return true;
            default:
                policy = VentilationOperatingModePolicy.Unknown;
                return false;
        }
    }

    public static bool TryParseGasKind(string? value, out GasKind gasKind)
    {
        switch (value?.Trim().ToUpperInvariant())
        {
            case "CO2":
                gasKind = GasKind.CO2;
                return true;
            case "NH3":
                gasKind = GasKind.NH3;
                return true;
            default:
                gasKind = GasKind.Unknown;
                return false;
        }
    }

    public static bool TryParseFanOperationMode(string? value, out FanOperationMode mode)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "sustain":
            case "always":
            case "持续":
            case "常开":
                mode = FanOperationMode.Sustain;
                return true;
            case "circulate":
            case "cycling":
            case "循环":
                mode = FanOperationMode.Circulate;
                return true;
            case "alternate":
            case "alternately":
            case "alternating":
            case "交替":
                mode = FanOperationMode.Alternately;
                return true;
            case "close":
            case "closed":
            case "关闭":
                mode = FanOperationMode.Closed;
                return true;
            default:
                mode = FanOperationMode.Unknown;
                return false;
        }
    }

    public static bool TryParseVentilationMode(string? value, out VentilationMode mode)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "mini":
            case "miniventilation":
            case "minimum":
            case "最小":
            case "最小通风":
                mode = VentilationMode.MiniVentilation;
                return true;
            case "transitional":
            case "transition":
            case "transitionalventilation":
            case "过渡":
            case "过渡通风":
                mode = VentilationMode.TransitionalVentilation;
                return true;
            case "longitudinal":
            case "tunnel":
            case "longitudinalventilation":
            case "纵向":
            case "纵向通风":
                mode = VentilationMode.LongitudinalVentilation;
                return true;
            default:
                mode = default;
                return false;
        }
    }
}

