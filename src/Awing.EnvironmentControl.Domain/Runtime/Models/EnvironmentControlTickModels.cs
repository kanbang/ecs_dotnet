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
/// 旧的 Tick 输入帧命名兼容层。
/// 后续调用方应直接使用 <see cref="EnvironmentControlInput"/>。
/// </summary>
[Obsolete("Use EnvironmentControlInput instead.")]
public sealed class EnvironmentControlInputFrame : EnvironmentControlInput
{
    public EnvironmentControlInput ToInput() => this;

    /// <summary>
    /// 旧的快照转换兼容层。
    /// </summary>
    [Obsolete("Use ToInput instead.")]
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
    public IReadOnlyList<VentilationCyclePlan> PublishedCycles { get; init; } = Array.Empty<VentilationCyclePlan>();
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
    public required EnvironmentControlInput InputFrame { get; init; }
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
    public VentilationCyclePlan? CurrentCycle { get; init; }
    public IReadOnlyList<VentilationCyclePlan> PlannedCycles { get; init; } = Array.Empty<VentilationCyclePlan>();
    public IReadOnlyList<ControlCommand> Commands { get; init; } = Array.Empty<ControlCommand>();
    public IReadOnlyList<EnvironmentControlEvent> Events { get; init; } = Array.Empty<EnvironmentControlEvent>();
    public IReadOnlyList<string> TriggeredRules { get; init; } = Array.Empty<string>();
    public string? Reason { get; init; }
}
