using Awing.EnvironmentControl.Domain.Configurations;

namespace Awing.EnvironmentControl.Domain.Runtime.Models;

// 这一组模型承载“运行态/Tick 输出”。
// 如果 VentilationPlanningModels 更偏控制算法内部语言，这里则更偏控制器对外发布与可视化消费语言。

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

/// <summary>
/// 外部传入控制器的一帧原始输入。
/// 与 Snapshot 基本同构，但保留在 Tick API 边界上，便于对外接口稳定。
/// </summary>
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

    /// <summary>
    /// 解析本帧控制输入实际使用的日龄。
    /// 优先级与 Scenario 保持一致，但基准时间固定取当前帧 Timestamp。
    /// </summary>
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

    /// <summary>
    /// 解析本帧控制输入实际使用的存栏。
    /// </summary>
    public int EffectiveCurrentQuantity(EnvironmentControlConfiguration configuration) =>
        CurrentQuantity ?? configuration.Breeding.CurrentQuantity;

    /// <summary>
    /// 把 Tick 边界输入转换成决策层使用的 Snapshot。
    /// 这里不会补全日龄与存栏，而是保留原始输入，让后续解析器自行处理。
    /// </summary>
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

/// <summary>
/// 已发布计划在运行态中的周期表示。
/// 与 VentilationCyclePlan 区别在于：它强调“此刻控制器认定的已发布/已执行视角”。
/// </summary>
public sealed class EnvironmentControlCycle
{
    public required Guid CycleId { get; init; }
    /// <summary>
    /// 周期在当前已发布时间线上的顺序号，而不是全局唯一历史编号。
    /// </summary>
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
    public bool WasAdjustedInCycle { get; init; }
    public int? OriginalFanOpenDurationSeconds { get; init; }
    public DateTimeOffset? OriginalEndTime { get; init; }
    public string? InCycleAdjustmentSummary { get; init; }
    public IReadOnlyList<ControlCommand> Commands { get; init; } = Array.Empty<ControlCommand>();
}

/// <summary>
/// 面向日志和可视化的事件，不参与控制闭环。
/// 用于解释模式变化、周期冻结、命令排程等可观察行为。
/// </summary>
public sealed class EnvironmentControlEvent
{
    public required DateTimeOffset Timestamp { get; init; }
    public required EnvironmentControlEventType Type { get; init; }
    public string? Label { get; init; }
    public string? Details { get; init; }
    public Guid? CycleId { get; init; }
    public int? CycleSequence { get; init; }
}

/// <summary>
/// 控制器跨 Tick 保存的运行态。
/// 这是 EnvironmentController 下次调用时最重要的“记忆输入”。
/// </summary>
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

    /// <summary>
    /// 空运行态。
    /// 表示控制器尚未积累任何历史记忆，可作为第一拍输入。
    /// </summary>
    public static EnvironmentControlState Empty { get; } = new();
}

/// <summary>
/// 一次 Tick 的完整输出快照。
/// 审阅时建议优先看：
/// StateBefore/StateAfter、DesiredMode/Mode、DemandAirVolume/PlannedAirVolume、PlannedCycles、Events。
/// </summary>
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
