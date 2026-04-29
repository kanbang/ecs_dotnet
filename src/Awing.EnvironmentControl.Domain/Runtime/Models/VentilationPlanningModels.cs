using Awing.EnvironmentControl.Domain.Configurations;
namespace Awing.EnvironmentControl.Domain.Runtime.Models;

// 这一组模型承载“规划态/决策态”。
// 审阅时可以按 Input -> Context -> Decision -> CyclePlan -> Plan 这条链路阅读。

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

/// <summary>
/// 一次规划使用的技术参数，而非业务配置。
/// 它控制未来展开多少周期、冻结窗口多大、风窗提前量多少等规划行为。
/// </summary>
public sealed class EnvironmentControlPlannerOptions
{
    public int PlanningCycleCount { get; init; } = 5;
    public TimeSpan FreezeLeadTime { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan AirInletLeadTime { get; init; } = TimeSpan.FromSeconds(5);
    public DayAgeSelectionMode CurveSelectionMode { get; init; } = DayAgeSelectionMode.LinearInterpolation;
}

/// <summary>
/// 统一的环控输入模型。
/// 它直接表达某一时刻的环境观测值与控制允许条件，是实时、模拟和分析共用的核心输入。
/// </summary>
public class EnvironmentControlInput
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
}

public sealed class MiniVentilationTrendState
{
    public int Direction { get; init; }
    public IReadOnlyList<double> Temperatures { get; init; } = Array.Empty<double>();
}

public sealed class VentilationAdjustmentTrendState
{
    public required DateTimeOffset StartTime { get; init; }
    public int Direction { get; init; }
    public IReadOnlyList<double> Samples { get; init; } = Array.Empty<double>();
}

public sealed class CrossModeTransitionState
{
    public required DateTimeOffset StartTime { get; init; }
    public required VentilationMode SourceMode { get; init; }
    public required VentilationMode TargetMode { get; init; }
}

public sealed class AirInletTarget
{
    public required string EquipmentId { get; init; }
    public double OpeningPercent { get; init; }
}

public sealed class EquipmentRunState
{
    public required string EquipmentId { get; init; }
    public TimeSpan AccumulatedOpenTime { get; init; }
    public TimeSpan AccumulatedCloseTime { get; init; }
    public DateTimeOffset? LastChangedAt { get; init; }
    public bool IsRunning { get; init; }
}

/// <summary>
/// 决策层需要的历史记忆。
/// 与当前输入分开建模，是因为很多渐变、趋势和冻结行为无法仅靠当前一拍输入推导。
/// </summary>
public sealed class VentilationControlState
{
    public double? PreviousDemandAirVolume { get; init; }
    public double? PreviousExecutedAirVolume { get; init; }
    public double? PreviousIndoorAverageTemperature { get; init; }
    public VentilationMode? CurrentMode { get; init; }
    public string? CurrentLevel { get; init; }
    public VentilationExecutionPhase CurrentExecutionPhase { get; init; } = VentilationExecutionPhase.Holding;
    public int CurrentVariableFanFrequency { get; init; }
    public double CurrentAirInletOpening { get; init; }
    public int CurrentAlternateSlot { get; init; }
    public int CurrentPlanRevision { get; init; }
    public DateTimeOffset? LastModeOrLevelChangeTimestamp { get; init; }
    public DateTimeOffset? LastAirVolumeChangeTimestamp { get; init; }
    public MiniVentilationTrendState? MiniTrend { get; init; }
    public VentilationAdjustmentTrendState? TranMiniAdjustmentTrend { get; init; }
    public VentilationAdjustmentTrendState? LongitudinalAdjustmentTrend { get; init; }
    public CrossModeTransitionState? CrossModeTransition { get; init; }
    public IReadOnlyList<EquipmentRunState> EquipmentStates { get; init; } = Array.Empty<EquipmentRunState>();

    public static VentilationControlState Empty { get; } = new();
}

/// <summary>
/// ContextResolver 的产物。
/// 用于缓存本轮已解析出的曲线值、阈值、修正值和限制值，减少决策层重复计算。
/// </summary>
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
    public double? TargetTemperature { get; init; }
    public double? ComfortTemperature { get; init; }
    public double? StartLongWindTemperature { get; init; }
    public double? LongitudinalOutdoorTemperatureThreshold { get; init; }
    public double? LongitudinalExitTemperatureThreshold { get; init; }
    public int? TransitionalMinAirVolume { get; init; }
    public int? TransitionalMaxAirVolume { get; init; }
    public int? MaxAirVolumeLimit { get; init; }
    public int? LongitudinalLevelLimitTemperature { get; init; }
    public double? HumidityHeatCompensationCoefficient { get; init; }
    public double? AirCoolingCompensationCoefficient { get; init; }
    public double? MinimumVentilationBaseRaw { get; init; }
    public double? MinimumVentilationBaseAfterRespiratoryRect { get; init; }
    public double? MinimumVentilationBase { get; init; }
    public int? CO2UpperLimit { get; init; }
    public int? CO2LowerLimit { get; init; }
    public int? NH3UpperLimit { get; init; }
    public double? TargetHumidity { get; init; }
    public double? TransitionalTargetPressure { get; init; }
    public double? LongitudinalTargetPressure { get; init; }
}

/// <summary>
/// 已经可执行的设备侧目标。
/// 它不再只是理论需求风量，而是频率、风窗开度、交替数量、单周期时长等执行参数集合。
/// </summary>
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
    public IReadOnlyList<AirInletTarget> AirInletTargets { get; init; } = Array.Empty<AirInletTarget>();
    public double PlannedAirVolume { get; init; }
    public TransitionalVentilationLevelConfiguration? TransitionalLevel { get; init; }
    public LongitudinalVentilationLevelConfiguration? LongitudinalLevel { get; init; }
}

/// <summary>
/// 本轮决策结果。
/// 会同时保留“期望模式/档位”和“最终实际执行模式/档位”相关信息，便于审阅差异。
/// </summary>
public sealed class VentilationDecision
{
    public required VentilationMode Mode { get; init; }
    public required VentilationMode DesiredMode { get; init; }
    public double? BaseAirVolume { get; init; }
    public double? RawDemandAirVolume { get; init; }
    public double? CorrectedAirVolume { get; init; }
    public double? ConstrainedDemandAirVolume { get; init; }
    public double? SelectedDemandAirVolume { get; init; }
    public double? ExecutedAirVolume { get; init; }
    public string? TargetLevel { get; init; }
    public string? RequestedLevel { get; init; }
    public VentilationExecutionPhase ExecutionPhase { get; init; }
    public required string Reason { get; init; }
    public IReadOnlyList<string> TriggeredRules { get; init; } = Array.Empty<string>();
    public MiniVentilationTrendState? MiniTrend { get; init; }
    public VentilationAdjustmentTrendState? TranMiniAdjustmentTrend { get; init; }
    public VentilationAdjustmentTrendState? LongitudinalAdjustmentTrend { get; init; }
    public CrossModeTransitionState? CrossModeTransition { get; init; }
    public required VentilationExecutionTarget ExecutionTarget { get; init; }
}

/// <summary>
/// 规划层产出的原子命令。
/// 后续执行调度层/事件流/可视化统一消费这一层，而不是直接操作 Decision。
/// 设计上它既是规划结果，也是执行时钟的最小派发单元。
/// </summary>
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

/// <summary>
/// 单个周期的规划结果。
/// CandidatePlan、PublishedPlan 和 RuntimeCycle 都围绕这个结构做不同视角的封装。
/// </summary>
public class VentilationCyclePlan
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
    public bool WasAdjustedInCycle { get; init; }
    public int? OriginalFanOpenDurationSeconds { get; init; }
    public DateTimeOffset? OriginalEndTime { get; init; }
    public string? InCycleAdjustmentSummary { get; init; }
    public IReadOnlyList<ControlCommand> Commands { get; init; } = Array.Empty<ControlCommand>();
}

/// <summary>
/// 一个完整发布版本的计划。
/// 正常情况下 Cycles 在时间轴上应连续、无空洞、无重叠。
/// </summary>
public sealed class VentilationPlan
{
    public int PlanRevision { get; init; }
    public DateTimeOffset GeneratedAt { get; init; }
    public TimeSpan FreezeLeadTime { get; init; }
    public IReadOnlyList<VentilationCyclePlan> Cycles { get; init; } = Array.Empty<VentilationCyclePlan>();
}

/// <summary>
/// 活动周期调整结果。
/// 它描述 Merge 阶段是否真的对当前活动周期做了周期内修正，以及修正后应被视为“实际执行结果”的关键字段。
/// </summary>
public sealed class ActiveCycleAdjustmentResult
{
    public bool WasAdjusted { get; init; }
    public string Action { get; init; } = "Keep";
    public string Reason { get; init; } = string.Empty;
    public VentilationCyclePlan? FinalCycle { get; init; }
    public double? EffectivePlannedAirVolume { get; init; }
    public int? EffectiveFanOpenDurationSeconds { get; init; }
    public DateTimeOffset? EffectiveEndTime { get; init; }
}

/// <summary>
/// 计划合并结果。
/// 除了新的发布时间轴，也会把活动周期的裁决结果一并暴露给运行态回写和日志层使用。
/// </summary>
public sealed class VentilationPlanMergeResult
{
    public required VentilationPlan PublishedPlan { get; init; }
    public required ActiveCycleAdjustmentResult ActiveCycleResult { get; init; }
}

/// <summary>
/// PlanningService 的完整输出。
/// 同时暴露候选计划与最终发布计划，便于审阅重规划覆盖效果。
/// </summary>
public sealed class VentilationPlanningResult
{
    public required EnvironmentControlInput Input { get; init; }
    public required ResolvedVentilationContext Context { get; init; }
    public required VentilationDecision Decision { get; init; }
    public required VentilationPlan CandidatePlan { get; init; }
    public required VentilationPlan PublishedPlan { get; init; }
    public required VentilationControlState NextState { get; init; }
}
