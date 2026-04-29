using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Execution;

public enum ControlCommandLifecycleState
{
    Planned = 0,
    Dispatched = 1,
    Executed = 2,
    Cancelled = 3
}

public enum CommandCatchUpMode
{
    DispatchDueCommands = 0,
    TreatPastAsExecuted = 1
}

public sealed class ScheduledControlCommand
{
    public required string CommandKey { get; init; }
    public required string LogicalCommandKey { get; init; }
    public required ControlCommand Command { get; init; }
    public ControlCommandLifecycleState State { get; init; } = ControlCommandLifecycleState.Planned;
    public DateTimeOffset? DispatchedAt { get; init; }
    public DateTimeOffset? ExecutedAt { get; init; }
    public DateTimeOffset? CancelledAt { get; init; }
}

public sealed class ControlCommandExecutionSnapshot
{
    public IReadOnlyList<ScheduledControlCommand> Commands { get; init; } = Array.Empty<ScheduledControlCommand>();

    public static ControlCommandExecutionSnapshot Empty { get; } = new();
}

/// <summary>
/// 控制命令执行调度器的持久状态。
/// 它显式保存每条命令的生命周期状态，由单消费者线程推进状态，不再依赖数组游标表达消费进度。
/// </summary>
public sealed class ControlCommandScheduleState
{
    public IReadOnlyList<ScheduledControlCommand> Commands { get; init; } = Array.Empty<ScheduledControlCommand>();

    public string PlanFingerprint { get; init; } = string.Empty;

    public static ControlCommandScheduleState Empty { get; } = new();
}

public sealed class ControlCommandScheduleUpdate
{
    public required ControlCommandScheduleState NextState { get; init; }
    public int PreservedCommandCount { get; init; }
    public int CancelledCommandCount { get; init; }
    public int AddedCommandCount { get; init; }
    public IReadOnlyList<ControlCommand> DueCommands { get; init; } = Array.Empty<ControlCommand>();
    public DateTimeOffset? NextExecuteAt { get; init; }
}

public sealed class ControlCommandDispatchResult
{
    public required IReadOnlyList<ControlCommand> DueCommands { get; init; }
    public required ControlCommandScheduleState NextState { get; init; }
    public DateTimeOffset? NextExecuteAt { get; init; }
}
