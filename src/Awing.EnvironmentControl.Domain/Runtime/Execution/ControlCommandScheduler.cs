using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Execution;

/// <summary>
/// 默认控制命令调度器。
/// 它维护显式命令状态表，由单消费者线程把命令从 Planned 推进到 Dispatched。
/// </summary>
public sealed class ControlCommandScheduler : IControlCommandScheduler
{
    public ControlCommandScheduleState Initialize(
        IReadOnlyList<VentilationCyclePlan> publishedCycles,
        DateTimeOffset clockStartTime,
        CommandCatchUpMode catchUpMode)
    {
        var commands = FlattenCommands(publishedCycles)
            .Select(command => new ScheduledControlCommand
            {
                CommandKey = ControlCommandKeyBuilder.BuildCommandKey(command),
                LogicalCommandKey = ControlCommandKeyBuilder.BuildLogicalCommandKey(command),
                Command = command,
                State = command.Timestamp < clockStartTime && catchUpMode == CommandCatchUpMode.TreatPastAsExecuted
                    ? ControlCommandLifecycleState.Executed
                    : ControlCommandLifecycleState.Planned,
                ExecutedAt = command.Timestamp < clockStartTime && catchUpMode == CommandCatchUpMode.TreatPastAsExecuted
                    ? clockStartTime
                    : null
            })
            .ToList();

        return new ControlCommandScheduleState
        {
            Commands = commands,
            PlanFingerprint = ComputeFingerprint(commands)
        };
    }

    public ControlCommandScheduleUpdate UpdatePlan(
        ControlCommandScheduleState state,
        IReadOnlyList<VentilationCyclePlan> publishedCycles,
        DateTimeOffset updatedAt,
        CommandCatchUpMode catchUpMode)
    {
        ArgumentNullException.ThrowIfNull(state);

        var existingByKey = state.Commands.ToDictionary(item => item.CommandKey, StringComparer.Ordinal);
        var existingByLogicalKey = state.Commands
            .GroupBy(item => item.LogicalCommandKey, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        var nextCommands = new List<ScheduledControlCommand>();
        var preservedCount = 0;
        var addedCount = 0;
        var cancelledCount = 0;
        var dueCommands = new List<ControlCommand>();

        foreach (var existing in state.Commands)
        {
            if (existing.State != ControlCommandLifecycleState.Planned || existing.Command.Timestamp <= updatedAt)
            {
                nextCommands.Add(existing);
                preservedCount++;
            }
        }

        var nextCommandKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var command in FlattenCommands(publishedCycles).Where(command => command.Timestamp > updatedAt))
        {
            var key = ControlCommandKeyBuilder.BuildCommandKey(command);
            nextCommandKeys.Add(key);

            if (existingByKey.TryGetValue(key, out var existing))
            {
                if (existing.State == ControlCommandLifecycleState.Planned)
                {
                    nextCommands.Add(existing);
                    preservedCount++;
                }

                continue;
            }

            var logicalKey = ControlCommandKeyBuilder.BuildLogicalCommandKey(command);
            // Once a logical command has crossed into dispatched/executed, replanning must not
            // recreate it as a new pending command. Cancelled is the only state that may be
            // followed by a newly planned logical-equivalent command at a different timestamp.
            if (existingByLogicalKey.TryGetValue(logicalKey, out var logicalMatches)
                && logicalMatches.Any(item => item.State != ControlCommandLifecycleState.Planned
                    && item.State != ControlCommandLifecycleState.Cancelled))
            {
                continue;
            }

            nextCommands.Add(new ScheduledControlCommand
            {
                CommandKey = key,
                LogicalCommandKey = logicalKey,
                Command = command,
                State = ControlCommandLifecycleState.Planned
            });
            addedCount++;
        }

        foreach (var command in FlattenCommands(publishedCycles).Where(command => command.Timestamp <= updatedAt))
        {
            var key = ControlCommandKeyBuilder.BuildCommandKey(command);
            if (existingByKey.ContainsKey(key))
            {
                continue;
            }

            var logicalKey = ControlCommandKeyBuilder.BuildLogicalCommandKey(command);
            if (existingByLogicalKey.TryGetValue(logicalKey, out var logicalMatches)
                && logicalMatches.Any(item => item.State != ControlCommandLifecycleState.Planned
                    && item.State != ControlCommandLifecycleState.Cancelled))
            {
                continue;
            }

            if (catchUpMode == CommandCatchUpMode.DispatchDueCommands)
            {
                dueCommands.Add(command);
            }

            nextCommands.Add(new ScheduledControlCommand
            {
                CommandKey = key,
                LogicalCommandKey = logicalKey,
                Command = command,
                State = catchUpMode == CommandCatchUpMode.DispatchDueCommands
                    ? ControlCommandLifecycleState.Dispatched
                    : ControlCommandLifecycleState.Executed,
                DispatchedAt = catchUpMode == CommandCatchUpMode.DispatchDueCommands ? updatedAt : null,
                ExecutedAt = catchUpMode == CommandCatchUpMode.TreatPastAsExecuted ? updatedAt : null
            });
            addedCount++;
        }

        foreach (var existing in state.Commands)
        {
            if (existing.State != ControlCommandLifecycleState.Planned
                || existing.Command.Timestamp <= updatedAt
                || nextCommandKeys.Contains(existing.CommandKey))
            {
                continue;
            }

            nextCommands.Add(new ScheduledControlCommand
            {
                CommandKey = existing.CommandKey,
                LogicalCommandKey = existing.LogicalCommandKey,
                Command = existing.Command,
                State = ControlCommandLifecycleState.Cancelled,
                CancelledAt = updatedAt
            });
            cancelledCount++;
        }

        var orderedCommands = nextCommands
            .OrderBy(item => item.Command.Timestamp)
            .ThenBy(item => item.Command.EquipmentType)
            .ThenBy(item => item.Command.EquipmentId, StringComparer.Ordinal)
            .ThenBy(item => item.Command.CommandType)
            .ThenBy(item => item.Command.Value ?? double.MinValue)
            .ThenBy(item => item.Command.CycleId)
            .ToList();

        var nextState = new ControlCommandScheduleState
        {
            Commands = orderedCommands,
            PlanFingerprint = ComputeFingerprint(orderedCommands)
        };

        return new ControlCommandScheduleUpdate
        {
            NextState = nextState,
            PreservedCommandCount = preservedCount,
            CancelledCommandCount = cancelledCount,
            AddedCommandCount = addedCount,
            DueCommands = dueCommands
                .OrderBy(command => command.Timestamp)
                .ThenBy(command => command.EquipmentType)
                .ThenBy(command => command.EquipmentId, StringComparer.Ordinal)
                .ThenBy(command => command.CommandType)
                .ThenBy(command => command.Value ?? double.MinValue)
                .ThenBy(command => command.CycleId)
                .ToList(),
            NextExecuteAt = ResolveNextExecuteAt(nextState)
        };
    }

    public ControlCommandDispatchResult AdvanceTo(
        ControlCommandScheduleState state,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(state);

        var dueCommands = new List<ControlCommand>();
        var nextCommands = new List<ScheduledControlCommand>(state.Commands.Count);

        foreach (var scheduled in state.Commands)
        {
            if (scheduled.State == ControlCommandLifecycleState.Planned
                && scheduled.Command.Timestamp <= now)
            {
                dueCommands.Add(scheduled.Command);
                nextCommands.Add(new ScheduledControlCommand
                {
                    CommandKey = scheduled.CommandKey,
                    LogicalCommandKey = scheduled.LogicalCommandKey,
                    Command = scheduled.Command,
                    State = ControlCommandLifecycleState.Dispatched,
                    DispatchedAt = now
                });
                continue;
            }

            nextCommands.Add(scheduled);
        }

        var nextState = new ControlCommandScheduleState
        {
            Commands = nextCommands,
            PlanFingerprint = state.PlanFingerprint
        };

        return new ControlCommandDispatchResult
        {
            DueCommands = dueCommands,
            NextState = nextState,
            NextExecuteAt = ResolveNextExecuteAt(nextState)
        };
    }

    private static IReadOnlyList<ControlCommand> FlattenCommands(IReadOnlyList<VentilationCyclePlan> publishedCycles) =>
        publishedCycles
            .SelectMany(cycle => cycle.Commands)
            .OrderBy(command => command.Timestamp)
            .ThenBy(command => command.EquipmentType)
            .ThenBy(command => command.EquipmentId, StringComparer.Ordinal)
            .ThenBy(command => command.CommandType)
            .ThenBy(command => command.Value ?? double.MinValue)
            .ThenBy(command => command.CycleId)
            .ToList();

    private static DateTimeOffset? ResolveNextExecuteAt(ControlCommandScheduleState state) =>
        state.Commands
            .Where(item => item.State == ControlCommandLifecycleState.Planned)
            .OrderBy(item => item.Command.Timestamp)
            .Select(item => (DateTimeOffset?)item.Command.Timestamp)
            .FirstOrDefault();

    private static string ComputeFingerprint(IReadOnlyList<ScheduledControlCommand> commands)
    {
        if (commands.Count == 0)
        {
            return "empty";
        }

        var builder = new StringBuilder(commands.Count * 64);
        foreach (var command in commands)
        {
            builder.Append(command.CommandKey).Append('|')
                .Append(command.LogicalCommandKey).Append('|')
                .Append((int)command.State).Append('|')
                .Append(command.DispatchedAt?.UtcTicks.ToString(CultureInfo.InvariantCulture) ?? "-").Append('|')
                .Append(command.ExecutedAt?.UtcTicks.ToString(CultureInfo.InvariantCulture) ?? "-").Append('|')
                .Append(command.CancelledAt?.UtcTicks.ToString(CultureInfo.InvariantCulture) ?? "-").Append(';');
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(bytes);
    }
}
