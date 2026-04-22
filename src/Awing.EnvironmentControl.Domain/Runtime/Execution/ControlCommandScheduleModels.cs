using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Execution;

/// <summary>
/// 控制命令执行调度器的持久状态。
/// 它只保存“当前已发布命令时间线”和“下一条待派发命令游标”，不负责生成命令本身。
/// </summary>
public sealed class ControlCommandScheduleState
{
    /// <summary>
    /// 当前已发布周期压平后的命令序列。
    /// 该序列已经按执行时间和稳定排序规则排列好，执行循环只需要顺序推进游标即可。
    /// </summary>
    public IReadOnlyList<ControlCommand> Commands { get; init; } = Array.Empty<ControlCommand>();

    /// <summary>
    /// 下一条尚未派发命令的索引。
    /// `Commands[0..NextCommandIndex)` 视为已经过去或已经派发，不会再次发出。
    /// </summary>
    public int NextCommandIndex { get; init; }

    /// <summary>
    /// 调度器初始化时绑定的执行时钟起点。
    /// 它用于跳过起点之前的历史命令，避免在执行循环重建时重放旧命令。
    /// </summary>
    public DateTimeOffset ClockStartTime { get; init; }

    /// <summary>
    /// 当前命令序列的轻量指纹。
    /// 主要用于日志、调试和工作台展示，不参与业务判断。
    /// </summary>
    public string PlanFingerprint { get; init; } = string.Empty;

    /// <summary>
    /// 空调度状态。
    /// 适合表示尚未绑定任何已发布周期的初始执行状态。
    /// </summary>
    public static ControlCommandScheduleState Empty { get; } = new();
}

/// <summary>
/// 一次重规划合并后的调度更新结果。
/// 它既告诉调用方新的调度状态，也说明本次保留、替换和新增了多少未来命令。
/// </summary>
public sealed class ControlCommandScheduleUpdate
{
    public required ControlCommandScheduleState NextState { get; init; }
    public int PreservedCommandCount { get; init; }
    public int ReplacedFutureCommandCount { get; init; }
    public int AddedFutureCommandCount { get; init; }
    public DateTimeOffset? NextExecuteAt { get; init; }
}

/// <summary>
/// 一次执行时钟推进后的派发结果。
/// DueCommands 表示这一拍需要交给外部执行器的命令集合，NextState 用于下一拍继续推进。
/// </summary>
public sealed class ControlCommandDispatchResult
{
    public required IReadOnlyList<ControlCommand> DueCommands { get; init; }
    public required ControlCommandScheduleState NextState { get; init; }
    public DateTimeOffset? NextExecuteAt { get; init; }
}
