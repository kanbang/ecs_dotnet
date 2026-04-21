using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Execution;

/// <summary>
/// 默认控制命令调度器。
/// 它直接复用规划层的 ControlCommand，不再额外引入执行态命令模型，
/// 只在调度状态中维护游标和未来替换语义。
/// </summary>
public sealed class ControlCommandScheduler : IControlCommandScheduler
{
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

    private static DateTimeOffset? ResolveNextExecuteAt(ControlCommandScheduleState state) =>
        state.NextCommandIndex >= 0 && state.NextCommandIndex < state.Commands.Count
            ? state.Commands[state.NextCommandIndex].Timestamp
            : null;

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
