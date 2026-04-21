using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Execution;

/// <summary>
/// 控制命令执行调度器的持久状态。
/// 它只保存“已发布时间线上的命令序列”和“下一个待派发游标”，
/// 不负责生成命令本身，命令仍然来自规划层发布的周期。
/// </summary>
public sealed class ControlCommandScheduleState
{
    /// <summary>
    /// 当前已发布时间线摊平后的命令序列，已按执行时间与设备顺序稳定排序。
    /// </summary>
    public IReadOnlyList<ControlCommand> Commands { get; init; } = Array.Empty<ControlCommand>();

    /// <summary>
    /// 下一条尚未派发命令的索引。
    /// Commands[0..NextCommandIndex) 视为已过去或已派发，不会再次发出。
    /// </summary>
    public int NextCommandIndex { get; init; }

    /// <summary>
    /// 调度器初始化时绑定的执行时钟起点。
    /// 它用于跳过起点之前的历史命令，避免重放。
    /// </summary>
    public DateTimeOffset ClockStartTime { get; init; }

    /// <summary>
    /// 当前已发布命令序列的轻量指纹。
    /// 主要用于日志、调试和审阅，不参与业务判断。
    /// </summary>
    public string PlanFingerprint { get; init; } = string.Empty;

    public static ControlCommandScheduleState Empty { get; } = new();
}

/// <summary>
/// 一次重规划合并后的调度更新结果。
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
/// </summary>
public sealed class ControlCommandDispatchResult
{
    public required IReadOnlyList<ControlCommand> DueCommands { get; init; }
    public required ControlCommandScheduleState NextState { get; init; }
    public DateTimeOffset? NextExecuteAt { get; init; }
}
