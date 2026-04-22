using System.Globalization;
using Awing.EnvironmentControl.App.ViewModels;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.App.Services;

public sealed class SimulationInstructionLogService
{
    public IReadOnlyList<SimulationInstructionEquipmentFilter> BuildEquipmentFilters(IReadOnlyList<ControlCommand> commands)
    {
        var filters = new List<SimulationInstructionEquipmentFilter>
        {
            SimulationInstructionEquipmentFilter.CreateAll()
        };

        filters.AddRange(commands
            .Select(command => new SimulationInstructionEquipmentFilter(
                Key: FormatEquipmentFilterKey(command),
                Title: FormatEquipmentDisplay(command)))
            .DistinctBy(item => item.Key)
            .OrderBy(item => item.Title, StringComparer.OrdinalIgnoreCase));

        return filters;
    }

    public IReadOnlyList<SimulationInstructionLogRowViewModel> BuildRows(
        IReadOnlyList<ControlCommand> commands,
        string selectedFilter)
    {
        var filteredCommands = commands
            .Where(command => MatchesInstructionFilter(command, selectedFilter))
            .OrderByDescending(item => item.Timestamp)
            .ThenByDescending(item => item.CycleSequence)
            .Take(60)
            .ToList();

        var rows = new List<SimulationInstructionLogRowViewModel>(filteredCommands.Count + 8);
        var latest = filteredCommands.FirstOrDefault();

        foreach (var cycleGroup in filteredCommands.GroupBy(BuildCycleGroupKey))
        {
            rows.Add(new SimulationInstructionGroupRowViewModel(
                cycleGroup.First().CycleSequence > 0 ? $"周期 #{cycleGroup.First().CycleSequence}" : "未归属周期",
                $"{cycleGroup.Count()} 条指令"));

            foreach (var command in cycleGroup)
            {
                var isLatest = ReferenceEquals(command, latest);
                rows.Add(new SimulationInstructionEntryRowViewModel(
                    command.Timestamp.ToString("HH:mm:ss.fff"),
                    FormatEquipmentDisplay(command),
                    FormatCommandAction(command),
                    FormatCommandValue(command),
                    command.CycleSequence > 0 ? $"#{command.CycleSequence}" : "-",
                    command.Reason ?? "-",
                    isLatest,
                    isLatest ? "#FFF4CC" : "#FFFFFFFF"));
            }
        }

        return rows;
    }

    public static string FormatCommandLabel(ControlCommand command) =>
        $"{FormatEquipmentDisplay(command)} {FormatCommandAction(command)} {FormatCommandValue(command)}".TrimEnd();

    private static string FormatEquipmentDisplay(ControlCommand command) =>
        string.IsNullOrWhiteSpace(command.EquipmentId)
            ? command.EquipmentType.ToString()
            : $"{FormatEquipmentType(command.EquipmentType)} / {command.EquipmentId}";

    private static string FormatEquipmentFilterKey(ControlCommand command) =>
        $"{(int)command.EquipmentType}:{command.EquipmentId}";

    private static bool MatchesInstructionFilter(ControlCommand command, string selectedFilter) =>
        string.IsNullOrWhiteSpace(selectedFilter)
        || string.Equals(selectedFilter, SimulationInstructionEquipmentFilter.AllKey, StringComparison.Ordinal)
        || string.Equals(selectedFilter, FormatEquipmentFilterKey(command), StringComparison.Ordinal);

    private static string BuildCycleGroupKey(ControlCommand command) =>
        command.CycleSequence > 0 ? $"Cycle:{command.CycleSequence}" : $"None:{command.Timestamp:yyyyMMddHHmmssfff}";

    private static string FormatEquipmentType(ControlledEquipmentType equipmentType) =>
        equipmentType switch
        {
            ControlledEquipmentType.AirInlet => "进风口",
            ControlledEquipmentType.FixedFanGroup => "定速风机",
            ControlledEquipmentType.VariableFanGroup => "变频风机",
            ControlledEquipmentType.StirringFanGroup => "搅拌风机",
            _ => equipmentType.ToString()
        };

    private static string FormatCommandAction(ControlCommand command) =>
        command.CommandType switch
        {
            ControlCommandType.TurnOn => "开启",
            ControlCommandType.TurnOff => "关闭",
            ControlCommandType.SetFrequency => "设置频率",
            ControlCommandType.SetOpening => "设置开度",
            _ => command.CommandType.ToString()
        };

    private static string FormatCommandValue(ControlCommand command)
    {
        if (command.Value is null)
        {
            return "-";
        }

        return string.IsNullOrWhiteSpace(command.Unit)
            ? command.Value.Value.ToString("0.##", CultureInfo.InvariantCulture)
            : $"{command.Value.Value.ToString("0.##", CultureInfo.InvariantCulture)} {command.Unit}";
    }
}
