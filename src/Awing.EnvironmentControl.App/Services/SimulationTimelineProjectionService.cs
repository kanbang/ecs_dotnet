using System.Globalization;
using Awing.EnvironmentControl.App.ViewModels;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.Kernel;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace Awing.EnvironmentControl.App.Services;

public sealed class SimulationTimelineProjectionService
{
    public SimulationTimelineProjectionResult Build(
        IReadOnlyList<EnvironmentControlTickResult> history,
        EnvironmentControlTickResult? tick,
        DateTimeOffset now)
    {
        var committedCycles = tick is null ? [] : CollectCommittedCycles(history, tick);
        var futureCycles = tick is null ? [] : CollectFuturePlannedCycles(tick);
        var cycles = tick is null ? [] : MergeTimelineCycles(committedCycles, futureCycles);
        var commands = cycles.SelectMany(item => item.Commands).OrderBy(item => item.Timestamp).ToList();
        var levelCodeMap = BuildLevelCodeMap(history, cycles);
        var maxLevelCode = Math.Max(1, levelCodeMap.Values.DefaultIfEmpty(1).Max());
        var maxAirVolume = ResolveMaxAirVolume(history, cycles);

        return new SimulationTimelineProjectionResult(
            BuildTimelineRangeLabel(history, cycles, commands, now),
            ResolveTimelineBounds(history, cycles, commands, now),
            levelCodeMap,
            Math.Max(10, Math.Ceiling(maxAirVolume * 1.15)),
            maxLevelCode + 0.5,
            5.5,
            tick is null ? [] : BuildAirVolumeSeries(history, cycles),
            tick is null ? [] : BuildEnvironmentSeries(history),
            tick is null ? [] : BuildModeSeries(history, cycles),
            tick is null ? [] : BuildLevelSeries(history, cycles, levelCodeMap),
            tick is null ? [] : BuildDetailedActionSeries(commands),
            BuildAirVolumeDemandPoints(history),
            BuildAirVolumeExecutedPoints(committedCycles),
            BuildAirVolumePlannedPoints(futureCycles),
            BuildCycleBoundaries(cycles),
            BuildSections(now, tick is not null));
    }

    private static List<VentilationCyclePlan> CollectCommittedCycles(
        IReadOnlyList<EnvironmentControlTickResult> history,
        EnvironmentControlTickResult? lastTick)
    {
        if (lastTick is null)
        {
            return [];
        }

        var map = new Dictionary<long, VentilationCyclePlan>();

        void AddCycle(VentilationCyclePlan? cycle)
        {
            if (cycle is null)
            {
                return;
            }

            map[cycle.StartTime.UtcTicks] = cycle;
        }

        foreach (var item in history)
        {
            if (item.CurrentCycle is { } cycle && cycle.StartTime <= lastTick.Timestamp)
            {
                AddCycle(cycle);
            }
        }

        AddCycle(lastTick.CurrentCycle);

        foreach (var cycle in lastTick.PlannedCycles.Where(cycle => cycle.IsFrozen && cycle.EndTime > lastTick.Timestamp))
        {
            AddCycle(cycle);
        }

        return map.Values
            .OrderBy(item => item.StartTime)
            .ThenBy(item => item.CycleSequence)
            .ToList();
    }

    private static List<VentilationCyclePlan> CollectFuturePlannedCycles(EnvironmentControlTickResult lastTick) =>
        lastTick.PlannedCycles
            .Where(cycle => !cycle.IsFrozen && cycle.EndTime > lastTick.Timestamp)
            .OrderBy(cycle => cycle.StartTime)
            .ThenBy(cycle => cycle.CycleSequence)
            .Select(cycle => (VentilationCyclePlan)cycle)
            .ToList();

    private static List<VentilationCyclePlan> MergeTimelineCycles(
        IReadOnlyList<VentilationCyclePlan> committedCycles,
        IReadOnlyList<VentilationCyclePlan> futureCycles)
    {
        var map = new Dictionary<long, VentilationCyclePlan>();

        foreach (var cycle in committedCycles)
        {
            map[cycle.StartTime.UtcTicks] = cycle;
        }

        foreach (var cycle in futureCycles)
        {
            map[cycle.StartTime.UtcTicks] = cycle;
        }

        return map.Values
            .OrderBy(item => item.StartTime)
            .ThenBy(item => item.CycleSequence)
            .ToList();
    }

    private static IReadOnlyList<ISeries> BuildAirVolumeSeries(
        IReadOnlyList<EnvironmentControlTickResult> history,
        IReadOnlyList<VentilationCyclePlan> cycles)
    {
        var demandHistory = history
            .Where(item => item.SelectedDemandAirVolume is not null)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, item.SelectedDemandAirVolume!.Value))
            .ToArray();

        var plannedHistory = history
            .Where(item => item.PlannedAirVolume is not null)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, item.PlannedAirVolume!.Value))
            .ToArray();

        var futurePlan = BuildStepPoints(cycles, cycle => cycle.PlannedAirVolume);

        var cycleTargets = cycles
            .Select(cycle => new DateTimePoint(cycle.StartTime.LocalDateTime, cycle.TargetAirVolume))
            .ToArray();

        return
        [
            new LineSeries<DateTimePoint>
            {
                Name = "需求曲线",
                Values = demandHistory,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0xD9, 0x6C, 0x06), 2.5f),
                LineSmoothness = 0,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"风量 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            },
            new LineSeries<DateTimePoint>
            {
                Name = "执行曲线",
                Values = plannedHistory,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0x11, 0x7A, 0x65), 2.5f),
                LineSmoothness = 0,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"风量 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            },
            new StepLineSeries<DateTimePoint>
            {
                Name = "未来规划",
                Values = futurePlan,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0x34, 0x98, 0xDB), 3f),
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"风量 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            },
            new ScatterSeries<DateTimePoint>
            {
                Name = "周期目标",
                Values = cycleTargets,
                GeometrySize = 10,
                Fill = new SolidColorPaint(new SKColor(0x8E, 0x44, 0xAD)),
                Stroke = null,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"目标 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            }
        ];
    }

    private static double ResolveMaxAirVolume(
        IReadOnlyList<EnvironmentControlTickResult> history,
        IReadOnlyList<VentilationCyclePlan> cycles)
    {
        var demandHistory = history
            .Where(item => item.SelectedDemandAirVolume is not null)
            .Select(item => item.SelectedDemandAirVolume!.Value);
        var plannedHistory = history
            .Where(item => item.PlannedAirVolume is not null)
            .Select(item => item.PlannedAirVolume!.Value);
        var futurePlan = BuildStepPoints(cycles, cycle => cycle.PlannedAirVolume)
            .Where(item => item.Value is not null)
            .Select(item => item.Value!.Value);

        return demandHistory
            .Concat(plannedHistory)
            .Concat(futurePlan)
            .DefaultIfEmpty(1d)
            .Max();
    }

    private static IReadOnlyList<SimulationTimelinePoint> BuildAirVolumeDemandPoints(
        IReadOnlyList<EnvironmentControlTickResult> history) =>
        history
            .Where(item => item.SelectedDemandAirVolume is not null)
            .Select(item => new SimulationTimelinePoint(item.Timestamp.LocalDateTime, item.SelectedDemandAirVolume!.Value))
            .ToList();

    private static IReadOnlyList<SimulationTimelinePoint> BuildAirVolumeExecutedPoints(
        IReadOnlyList<VentilationCyclePlan> cycles) =>
        BuildStepPoints(cycles, cycle => cycle.PlannedAirVolume)
            .Where(item => item.Value is not null)
            .Select(item => new SimulationTimelinePoint(item.DateTime, item.Value!.Value))
            .ToList();

    private static IReadOnlyList<SimulationTimelinePoint> BuildAirVolumePlannedPoints(
        IReadOnlyList<VentilationCyclePlan> cycles) =>
        BuildStepPoints(cycles, cycle => cycle.PlannedAirVolume)
            .Where(item => item.Value is not null)
            .Select(item => new SimulationTimelinePoint(item.DateTime, item.Value!.Value))
            .ToList();

    private static IReadOnlyList<SimulationCycleBoundaryViewModel> BuildCycleBoundaries(
        IReadOnlyList<VentilationCyclePlan> cycles) =>
        cycles
            .OrderBy(item => item.StartTime)
            .Select(item => new SimulationCycleBoundaryViewModel(
                item.CycleSequence,
                item.StartTime.LocalDateTime,
                item.EndTime.LocalDateTime,
                item.IsFrozen))
            .ToList();

    private static IReadOnlyList<ISeries> BuildModeSeries(
        IReadOnlyList<EnvironmentControlTickResult> history,
        IReadOnlyList<VentilationCyclePlan> cycles)
    {
        var desiredHistory = history
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, ModeToCode(item.DesiredMode)))
            .ToArray();
        var actualHistory = history
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, ModeToCode(item.Mode)))
            .ToArray();
        var futurePlan = BuildStepPoints(cycles, cycle => ModeToCode(cycle.Mode));

        return
        [
            BuildStepSeries("期望模式", desiredHistory, new SKColor(0xF5, 0xA6, 0x23)),
            BuildStepSeries("实际模式", actualHistory, new SKColor(0xE6, 0x7E, 0x22)),
            BuildStepSeries("规划模式", futurePlan, new SKColor(0x34, 0x98, 0xDB))
        ];
    }

    private static IReadOnlyList<ISeries> BuildEnvironmentSeries(IReadOnlyList<EnvironmentControlTickResult> history)
    {
        var indoorTemperature = history
            .Where(item => item.InputFrame.IndoorAvgTemp is not null)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, item.InputFrame.IndoorAvgTemp!.Value))
            .ToArray();
        var outdoorTemperature = history
            .Where(item => item.InputFrame.OutdoorTemp is not null)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, item.InputFrame.OutdoorTemp!.Value))
            .ToArray();
        var humidity = history
            .Where(item => item.InputFrame.Humidity is not null)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, item.InputFrame.Humidity!.Value))
            .ToArray();
        var pressure = history
            .Where(item => item.InputFrame.Pressure is not null)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, item.InputFrame.Pressure!.Value))
            .ToArray();

        return
        [
            new LineSeries<DateTimePoint>
            {
                Name = "舍内温度",
                Values = indoorTemperature,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0xC0, 0x39, 0x2B), 2.4f),
                LineSmoothness = 0,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"温度 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            },
            new LineSeries<DateTimePoint>
            {
                Name = "室外温度",
                Values = outdoorTemperature,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0x2E, 0x86, 0xC1), 2.4f),
                LineSmoothness = 0,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"温度 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            },
            new LineSeries<DateTimePoint>
            {
                Name = "湿度",
                Values = humidity,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0x16, 0xA0, 0x85), 2.4f),
                LineSmoothness = 0,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"湿度 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            },
            new LineSeries<DateTimePoint>
            {
                Name = "负压",
                Values = pressure,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0x8E, 0x44, 0xAD), 2.4f),
                LineSmoothness = 0,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"负压 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            }
        ];
    }

    private static IReadOnlyList<ISeries> BuildLevelSeries(
        IReadOnlyList<EnvironmentControlTickResult> history,
        IReadOnlyList<VentilationCyclePlan> cycles,
        IReadOnlyDictionary<string, int> levelCodeMap)
    {
        var requested = history
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, LevelToCode(item.RequestedLevel, levelCodeMap)))
            .ToArray();
        var executed = history
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, LevelToCode(item.Level, levelCodeMap)))
            .ToArray();
        var future = BuildStepPoints(cycles, cycle => LevelToCode(cycle.Level, levelCodeMap));

        return
        [
            BuildStepSeries("请求档位", requested, new SKColor(0x8E, 0x44, 0xAD)),
            BuildStepSeries("执行档位", executed, new SKColor(0x24, 0x71, 0xA3)),
            BuildStepSeries("规划档位", future, new SKColor(0x16, 0xA0, 0x85))
        ];
    }

    private static SimulationTimelineSections BuildSections(DateTimeOffset now, bool hasTick)
    {
        if (!hasTick)
        {
            return new SimulationTimelineSections([], []);
        }

        var currentLine = new RectangularSection
        {
            Xi = now.Ticks,
            Xj = now.AddSeconds(1).Ticks,
            Fill = new SolidColorPaint(new SKColor(0xC0, 0x39, 0x2B, 180)),
            Stroke = null
        };

        return new SimulationTimelineSections([currentLine], [currentLine]);
    }

    private static Dictionary<string, int> BuildLevelCodeMap(
        IReadOnlyList<EnvironmentControlTickResult> history,
        IReadOnlyList<VentilationCyclePlan> cycles)
    {
        var levels = history
            .SelectMany(item => new[] { item.RequestedLevel, item.Level })
            .Concat(cycles.Select(item => item.Level))
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(SortLevelToken)
            .ToList();

        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < levels.Count; index++)
        {
            map[levels[index]!] = index + 1;
        }

        return map;
    }

    private static string BuildTimelineRangeLabel(
        IReadOnlyList<EnvironmentControlTickResult> history,
        IReadOnlyList<VentilationCyclePlan> cycles,
        IReadOnlyList<ControlCommand> commands,
        DateTimeOffset now)
    {
        var allTimes = history.Select(item => item.Timestamp)
            .Concat(cycles.Select(item => item.StartTime))
            .Concat(cycles.Select(item => item.EndTime))
            .Concat(commands.Select(item => item.Timestamp))
            .DefaultIfEmpty(now)
            .OrderBy(item => item)
            .ToList();

        return $"全时段 {allTimes[0]:HH:mm:ss} - {allTimes[^1]:HH:mm:ss}";
    }

    private static (long MinTicks, long MaxTicks) ResolveTimelineBounds(
        IReadOnlyList<EnvironmentControlTickResult> history,
        IReadOnlyList<VentilationCyclePlan> cycles,
        IReadOnlyList<ControlCommand> commands,
        DateTimeOffset now)
    {
        var allTicks = history.Select(item => item.Timestamp.Ticks)
            .Concat(cycles.Select(item => item.StartTime.Ticks))
            .Concat(cycles.Select(item => item.EndTime.Ticks))
            .Concat(commands.Select(item => item.Timestamp.Ticks))
            .DefaultIfEmpty(now.Ticks)
            .OrderBy(item => item)
            .ToList();

        return (allTicks[0], allTicks[^1]);
    }

    private static IReadOnlyList<ISeries> BuildDetailedActionSeries(IReadOnlyList<ControlCommand> commands)
    {
        var sortedCommands = commands
            .OrderBy(item => item.Timestamp)
            .ThenBy(item => item.EquipmentType)
            .ThenBy(item => item.EquipmentId, StringComparer.Ordinal)
            .ToList();
        var openingState = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        var variableFrequency = new List<DateTimePoint>();
        var fixedFanOn = new List<DateTimePoint>();
        var fixedFanOff = new List<DateTimePoint>();
        var airInletOpening = new List<DateTimePoint>();
        var airInletClosing = new List<DateTimePoint>();

        foreach (var command in sortedCommands)
        {
            switch (command.EquipmentType)
            {
                case ControlledEquipmentType.VariableFanGroup:
                    variableFrequency.Add(new DateTimePoint(command.Timestamp.LocalDateTime, 1));
                    break;

                case ControlledEquipmentType.FixedFanGroup when command.CommandType == ControlCommandType.TurnOn:
                    fixedFanOn.Add(new DateTimePoint(command.Timestamp.LocalDateTime, 2));
                    break;

                case ControlledEquipmentType.FixedFanGroup when command.CommandType == ControlCommandType.TurnOff:
                    fixedFanOff.Add(new DateTimePoint(command.Timestamp.LocalDateTime, 3));
                    break;

                case ControlledEquipmentType.AirInlet when command.CommandType == ControlCommandType.SetOpening:
                {
                    var targetOpening = command.Value ?? 0;
                    var previousOpening = openingState.TryGetValue(command.EquipmentId, out var knownOpening)
                        ? knownOpening
                        : 0;

                    if (targetOpening >= previousOpening)
                    {
                        airInletOpening.Add(new DateTimePoint(command.Timestamp.LocalDateTime, 4));
                    }
                    else
                    {
                        airInletClosing.Add(new DateTimePoint(command.Timestamp.LocalDateTime, 5));
                    }

                    openingState[command.EquipmentId] = targetOpening;
                    break;
                }
            }
        }

        return
        [
            BuildScatterSeries("变频调频", variableFrequency, new SKColor(0x7D, 0x3C, 0x98)),
            BuildScatterSeries("定速风机开", fixedFanOn, new SKColor(0x1F, 0x7A, 0x5A)),
            BuildScatterSeries("定速风机关", fixedFanOff, new SKColor(0xC0, 0x39, 0x2B)),
            BuildScatterSeries("风窗开大", airInletOpening, new SKColor(0x2E, 0x86, 0xC1)),
            BuildScatterSeries("风窗关小", airInletClosing, new SKColor(0xD6, 0x89, 0x10))
        ];
    }

    private static List<DateTimePoint> BuildStepPoints<T>(
        IReadOnlyList<T> segments,
        Func<T, DateTimeOffset> startSelector,
        Func<T, DateTimeOffset> endSelector,
        Func<T, double> valueSelector)
    {
        var result = new List<DateTimePoint>();
        foreach (var segment in segments)
        {
            var start = startSelector(segment).LocalDateTime;
            var end = endSelector(segment).LocalDateTime;
            var value = valueSelector(segment);

            result.Add(new DateTimePoint(start, value));
            result.Add(new DateTimePoint(end, value));
        }

        return result;
    }

    private static List<DateTimePoint> BuildStepPoints(
        IReadOnlyList<VentilationCyclePlan> cycles,
        Func<VentilationCyclePlan, double> valueSelector) =>
        BuildStepPoints(cycles, item => item.StartTime, item => item.EndTime, valueSelector);

    private static double ModeToCode(VentilationMode mode) =>
        mode switch
        {
            VentilationMode.MiniVentilation => 1,
            VentilationMode.TransitionalVentilation => 2,
            VentilationMode.LongitudinalVentilation => 3,
            _ => 0
        };

    private static int LevelToCode(string? level, IReadOnlyDictionary<string, int> levelCodeMap)
    {
        if (string.IsNullOrWhiteSpace(level))
        {
            return 0;
        }

        return levelCodeMap.TryGetValue(level, out var code) ? code : 0;
    }

    private static double SortLevelToken(string? level)
    {
        if (string.IsNullOrWhiteSpace(level))
        {
            return double.MaxValue;
        }

        var digits = new string(level.Where(char.IsDigit).ToArray());
        return double.TryParse(digits, out var number)
            ? number
            : double.MaxValue - 1;
    }

    private static StepLineSeries<DateTimePoint> BuildStepSeries(string name, IReadOnlyList<DateTimePoint> values, SKColor color) =>
        new()
        {
            Name = name,
            Values = values,
            GeometrySize = 0,
            GeometryFill = null,
            Fill = null,
            Stroke = new SolidColorPaint(color, 2.5f),
            XToolTipLabelFormatter = point => FormatTooltipTime(point),
            YToolTipLabelFormatter = point => $"{point.Coordinate.PrimaryValue:0.##}",
            AnimationsSpeed = TimeSpan.Zero
        };

    private static ScatterSeries<DateTimePoint> BuildScatterSeries(string name, IReadOnlyList<DateTimePoint> values, SKColor color) =>
        new()
        {
            Name = name,
            Values = values,
            GeometrySize = 11,
            Fill = new SolidColorPaint(color),
            Stroke = null,
            XToolTipLabelFormatter = point => FormatTooltipTime(point),
            YToolTipLabelFormatter = point => $"{point.Coordinate.PrimaryValue:0.##}",
            AnimationsSpeed = TimeSpan.Zero
        };

    private static string FormatTooltipTime(ChartPoint point)
    {
        var ticks = (long)point.Coordinate.SecondaryValue;
        return new DateTime(ticks).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }
}

public sealed record SimulationTimelineProjectionResult(
    string TimelineRangeLabel,
    (long MinTicks, long MaxTicks) TimelineBounds,
    IReadOnlyDictionary<string, int> LevelCodeMap,
    double AirVolumeAxisMax,
    double LevelAxisMax,
    double ActionAxisMax,
    IReadOnlyList<ISeries> AirVolumeSeries,
    IReadOnlyList<ISeries> EnvironmentSeries,
    IReadOnlyList<ISeries> ModeSeries,
    IReadOnlyList<ISeries> LevelSeries,
    IReadOnlyList<ISeries> ActionSeries,
    IReadOnlyList<SimulationTimelinePoint> AirVolumeDemandPoints,
    IReadOnlyList<SimulationTimelinePoint> AirVolumeExecutedPoints,
    IReadOnlyList<SimulationTimelinePoint> AirVolumePlannedPoints,
    IReadOnlyList<SimulationCycleBoundaryViewModel> TimelineCycleBoundaries,
    SimulationTimelineSections Sections);

public sealed record SimulationTimelineSections(
    IReadOnlyList<RectangularSection> WithCycles,
    IReadOnlyList<RectangularSection> CurrentOnly);
