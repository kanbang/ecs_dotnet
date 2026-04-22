using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Execution;

/// <summary>
/// 默认控制命令调度器。
/// 它直接复用规划层产出的 <see cref="ControlCommand"/>，通过维护“下一条待执行命令索引”
/// 把低频规划生成的时间线转换成高频执行循环可以持续推进的调度状态。
/// </summary>
public sealed class ControlCommandScheduler : IControlCommandScheduler
{
    /// <summary>
    /// 用当前已发布周期初始化调度状态。
    /// 初始化时会把周期内所有命令压平成单一时间线，并跳过时钟起点之前的历史命令。
    /// </summary>
    public ControlCommandScheduleState Initialize(
        IReadOnlyList<EnvironmentControlCycle> publishedCycles,
        DateTimeOffset clockStartTime)
    {
        var commands = FlattenCommands(publishedCycles);
        return new ControlCommandScheduleState
        {
            Commands = commands,
            NextCommandIndex = FindFirstDispatchableIndex(commands, clockStartTime),
            ClockStartTime = clockStartTime,
            PlanFingerprint = ComputeFingerprint(commands)
        };
    }

    /// <summary>
    /// 用一轮新的已发布周期更新调度状态。
    /// 已经过去或已经进入执行游标之前的命令保持不变，只替换 updatedAt 之后的未来命令。
    /// 这样可以保证重规划时不会把旧命令重新插回执行时间线。
    /// </summary>
    public ControlCommandScheduleUpdate UpdatePlan(
        ControlCommandScheduleState state,
        IReadOnlyList<EnvironmentControlCycle> publishedCycles,
        DateTimeOffset updatedAt)
    {
        ArgumentNullException.ThrowIfNull(state);

        var nextCommandIndex = Math.Clamp(state.NextCommandIndex, 0, state.Commands.Count);
        var preservedCount = FindFirstFutureIndex(state.Commands, updatedAt);
        if (preservedCount < nextCommandIndex)
        {
            preservedCount = nextCommandIndex;
        }

        var mergedCommands = state.Commands.Take(preservedCount).ToList();
        var futureCommands = FlattenCommands(publishedCycles)
            .Where(command => command.Timestamp > updatedAt)
            .ToList();

        mergedCommands.AddRange(futureCommands);

        var nextState = new ControlCommandScheduleState
        {
            Commands = mergedCommands,
            NextCommandIndex = nextCommandIndex,
            ClockStartTime = state.ClockStartTime,
            PlanFingerprint = ComputeFingerprint(mergedCommands)
        };

        return new ControlCommandScheduleUpdate
        {
            NextState = nextState,
            PreservedCommandCount = preservedCount,
            ReplacedFutureCommandCount = Math.Max(state.Commands.Count - preservedCount, 0),
            AddedFutureCommandCount = futureCommands.Count,
            NextExecuteAt = ResolveNextExecuteAt(nextState)
        };
    }

    /// <summary>
    /// 把执行时钟推进到指定时刻，返回截至该时刻所有应派发但尚未派发的命令。
    /// 调度器本身不解释命令语义，只负责按时间顺序、且最多一次地把命令交给上层。
    /// </summary>
    public ControlCommandDispatchResult AdvanceTo(
        ControlCommandScheduleState state,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(state);

        var nextIndex = Math.Clamp(state.NextCommandIndex, 0, state.Commands.Count);
        var dueCommands = new List<ControlCommand>();

        while (nextIndex < state.Commands.Count && state.Commands[nextIndex].Timestamp <= now)
        {
            dueCommands.Add(state.Commands[nextIndex]);
            nextIndex++;
        }

        var nextState = new ControlCommandScheduleState
        {
            Commands = state.Commands,
            NextCommandIndex = nextIndex,
            ClockStartTime = state.ClockStartTime,
            PlanFingerprint = state.PlanFingerprint
        };

        return new ControlCommandDispatchResult
        {
            DueCommands = dueCommands,
            NextState = nextState,
            NextExecuteAt = ResolveNextExecuteAt(nextState)
        };
    }

    /// <summary>
    /// 把所有已发布周期中的命令压平成单一时间轴。
    /// 统一排序规则保证相同时间戳下的命令顺序稳定，便于调试、对拍和指纹计算。
    /// </summary>
    private static IReadOnlyList<ControlCommand> FlattenCommands(IReadOnlyList<EnvironmentControlCycle> publishedCycles) =>
        publishedCycles
            .SelectMany(cycle => cycle.Commands)
            .OrderBy(command => command.Timestamp)
            .ThenBy(command => command.EquipmentType)
            .ThenBy(command => command.EquipmentId, StringComparer.Ordinal)
            .ThenBy(command => command.CommandType)
            .ThenBy(command => command.Value ?? double.MinValue)
            .ThenBy(command => command.CycleId)
            .ToList();

    /// <summary>
    /// 找到时钟起点之后第一条可派发命令的位置。
    /// 起点之前的命令视为历史命令，不会在执行循环启动时被重放。
    /// </summary>
    private static int FindFirstDispatchableIndex(IReadOnlyList<ControlCommand> commands, DateTimeOffset clockStartTime)
    {
        for (var index = 0; index < commands.Count; index++)
        {
            if (commands[index].Timestamp >= clockStartTime)
            {
                return index;
            }
        }

        return commands.Count;
    }

    /// <summary>
    /// 找到 updatedAt 之后第一条未来命令的位置。
    /// 调度计划更新时，只允许从这个位置开始替换后半段时间线。
    /// </summary>
    private static int FindFirstFutureIndex(IReadOnlyList<ControlCommand> commands, DateTimeOffset updatedAt)
    {
        for (var index = 0; index < commands.Count; index++)
        {
            if (commands[index].Timestamp > updatedAt)
            {
                return index;
            }
        }

        return commands.Count;
    }

    /// <summary>
    /// 解析当前状态下下一条待执行命令的时间。
    /// 如果已经没有未执行命令，则返回 null。
    /// </summary>
    private static DateTimeOffset? ResolveNextExecuteAt(ControlCommandScheduleState state) =>
        state.NextCommandIndex >= 0 && state.NextCommandIndex < state.Commands.Count
            ? state.Commands[state.NextCommandIndex].Timestamp
            : null;

    /// <summary>
    /// 为当前命令序列计算稳定指纹。
    /// 该值主要用于日志、调试和工作台展示，帮助判断一次重规划是否真的改变了命令时间线。
    /// </summary>
    private static string ComputeFingerprint(IReadOnlyList<ControlCommand> commands)
    {
        if (commands.Count == 0)
        {
            return "empty";
        }

        var builder = new StringBuilder(commands.Count * 48);
        foreach (var command in commands)
        {
            builder.Append(command.Timestamp.UtcTicks.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append((int)command.EquipmentType).Append('|')
                .Append(command.EquipmentId).Append('|')
                .Append((int)command.CommandType).Append('|')
                .Append(command.Value?.ToString("R", CultureInfo.InvariantCulture) ?? "-").Append('|')
                .Append(command.Unit ?? "-").Append('|')
                .Append(command.CycleId).Append('|')
                .Append(command.CycleSequence).Append(';');
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(bytes);
    }
}
