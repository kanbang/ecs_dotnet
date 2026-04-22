using Awing.EnvironmentControl.App.ViewModels;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.App.Services;

public sealed class SimulationCycleSnapshotService(
    EnvironmentControlConfiguration configuration,
    IReadOnlyList<string> variableFanCatalog)
{
    public SimulationCycleSnapshotResult Build(
        EnvironmentControlTickResult tick,
        IReadOnlyList<EnvironmentControlTickResult> history)
    {
        var cycle = tick.CurrentCycle;
        if (cycle is null)
        {
            return SimulationCycleSnapshotResult.Empty;
        }

        var totalSeconds = Math.Max(1, (cycle.EndTime - cycle.StartTime).TotalSeconds);
        var elapsedSeconds = Math.Clamp((tick.Timestamp - cycle.StartTime).TotalSeconds, 0, totalSeconds);
        var remainingSeconds = Math.Max(0, totalSeconds - elapsedSeconds);
        var baselineCycle = ResolveCycleExecutionBaseline(history, cycle);
        var baselineCycleSeconds = Math.Max(1, (baselineCycle.EndTime - baselineCycle.StartTime).TotalSeconds);
        var baselineFanOpenSeconds = baselineCycle.FanOpenDurationSeconds;
        var showOriginal =
            Math.Abs(baselineCycleSeconds - totalSeconds) > 0.5
            || baselineFanOpenSeconds != cycle.FanOpenDurationSeconds
            || Math.Abs(baselineCycle.PlannedAirVolume - cycle.PlannedAirVolume) >= 1;

        var visualSummary =
            $"周期 #{cycle.CycleSequence}  {cycle.StartTime:HH:mm:ss} - {cycle.EndTime:HH:mm:ss}，当前时刻 {tick.Timestamp:HH:mm:ss}。";
        var keyFacts = showOriginal
            ? $"开始执行：{baselineCycleSeconds:0}s 周期，开机 {baselineFanOpenSeconds}s；当前实时：{totalSeconds:0}s 周期，已运行 {elapsedSeconds:0}s，开机 {cycle.FanOpenDurationSeconds}s，结束 {cycle.EndTime:HH:mm:ss}"
            : $"当前实时：{totalSeconds:0}s 周期 | 已运行 {elapsedSeconds:0}s | 剩余 {remainingSeconds:0}s | " +
              $"开机 {cycle.FanOpenDurationSeconds}s ({Math.Clamp(cycle.FanOpenDurationSeconds / totalSeconds, 0, 1):P0}) | " +
              $"停机 {Math.Max(totalSeconds - cycle.FanOpenDurationSeconds, 0):0}s | 交替 {cycle.AlternateRunCount} | 风量 {cycle.PlannedAirVolume:0.##}";
        var plannedAirVolumeChange = (baselineCycle.PlannedAirVolume, cycle.PlannedAirVolume);
        var durationDeltaSeconds = (int)Math.Round(totalSeconds - baselineCycleSeconds, MidpointRounding.AwayFromZero);
        var fanOpenDeltaSeconds = cycle.FanOpenDurationSeconds - baselineFanOpenSeconds;

        return new SimulationCycleSnapshotResult(
            visualSummary,
            keyFacts,
            BuildCycleBand(
                tick,
                cycle,
                totalSeconds,
                elapsedSeconds,
                baselineCycleSeconds,
                baselineFanOpenSeconds),
            BuildCycleMetrics(
                cycle,
                totalSeconds,
                baselineCycleSeconds,
                durationDeltaSeconds,
                baselineFanOpenSeconds,
                fanOpenDeltaSeconds,
                plannedAirVolumeChange),
            BuildAirInletCards(tick),
            BuildFanZones(tick));
    }

    private static EnvironmentControlCycle ResolveCycleExecutionBaseline(
        IReadOnlyList<EnvironmentControlTickResult> history,
        EnvironmentControlCycle cycle)
    {
        var baselineTick = history
            .Where(item => item.CurrentCycle is not null && item.CurrentCycle.CycleId == cycle.CycleId)
            .OrderBy(item => item.Timestamp)
            .FirstOrDefault();

        return baselineTick?.CurrentCycle ?? cycle;
    }

    private static IReadOnlyList<SimulationCycleMetricViewModel> BuildCycleMetrics(
        EnvironmentControlCycle cycle,
        double totalSeconds,
        double baselineCycleSeconds,
        int durationDeltaSeconds,
        int originalFanOpenSeconds,
        int fanOpenDeltaSeconds,
        (double Original, double Current)? plannedAirVolumeChange)
    {
        if (!cycle.WasAdjustedInCycle)
        {
            return
            [
                new SimulationCycleMetricViewModel(
                    "当前周期",
                    $"{totalSeconds:0}s",
                    $"开机 {cycle.FanOpenDurationSeconds}s | 结束 {cycle.EndTime:HH:mm:ss}",
                    "#2E4A62",
                    "#F5F9FC"),
                new SimulationCycleMetricViewModel(
                    "计划风量",
                    $"{cycle.PlannedAirVolume:0.##}",
                    $"当前执行风量 | 交替 {cycle.AlternateRunCount}",
                    "#1D6F42",
                    "#F3FBF6")
            ];
        }

        var metrics = new List<SimulationCycleMetricViewModel>
        {
            new(
                "周期结束",
                FormatDurationDelta(durationDeltaSeconds),
                $"执行起点 {cycle.StartTime.AddSeconds(baselineCycleSeconds):HH:mm:ss} -> 当前 {cycle.EndTime:HH:mm:ss}",
                durationDeltaSeconds <= 0 ? "#B45309" : "#1D4ED8",
                durationDeltaSeconds <= 0 ? "#FFF7ED" : "#EFF6FF")
        };

        if (plannedAirVolumeChange is { } volumeChange)
        {
            var delta = volumeChange.Current - volumeChange.Original;
            metrics.Add(new SimulationCycleMetricViewModel(
                "计划风量",
                FormatSignedNumber(delta),
                $"执行起点 {volumeChange.Original:0.##} -> 当前 {volumeChange.Current:0.##}",
                delta >= 0 ? "#B45309" : "#2563EB",
                delta >= 0 ? "#FFF7ED" : "#EFF6FF"));
        }
        else
        {
            metrics.Add(new SimulationCycleMetricViewModel(
                "计划风量",
                $"{cycle.PlannedAirVolume:0.##}",
                "当前实时计划风量",
                "#1D6F42",
                "#F3FBF6"));
        }

        metrics.Add(new SimulationCycleMetricViewModel(
            "开机段",
            fanOpenDeltaSeconds == 0 ? $"{cycle.FanOpenDurationSeconds}s" : FormatDurationDelta(fanOpenDeltaSeconds),
            $"执行起点 {originalFanOpenSeconds}s -> 当前 {cycle.FanOpenDurationSeconds}s",
            fanOpenDeltaSeconds > 0 ? "#B45309" : fanOpenDeltaSeconds < 0 ? "#2563EB" : "#2E4A62",
            fanOpenDeltaSeconds > 0 ? "#FFF7ED" : fanOpenDeltaSeconds < 0 ? "#EFF6FF" : "#F5F9FC"));

        return metrics;
    }

    private static SimulationCycleBandViewModel BuildCycleBand(
        EnvironmentControlTickResult tick,
        EnvironmentControlCycle cycle,
        double totalSeconds,
        double elapsedSeconds,
        double originalCycleSeconds,
        int originalFanOpenSeconds)
    {
        const double bandWidth = 720;
        const double cursorWidth = 2;
        var showOriginal = cycle.WasAdjustedInCycle
            && (Math.Abs(originalCycleSeconds - totalSeconds) > 0.5 || originalFanOpenSeconds != cycle.FanOpenDurationSeconds);
        var axisSeconds = Math.Max(totalSeconds, originalCycleSeconds);
        var originalLaneWidth = showOriginal
            ? Math.Clamp(originalCycleSeconds / axisSeconds, 0, 1) * bandWidth
            : 0;
        var currentLaneWidth = Math.Clamp(totalSeconds / axisSeconds, 0, 1) * bandWidth;

        var originalOpenWidth = showOriginal
            ? Math.Clamp(originalFanOpenSeconds / axisSeconds, 0, 1) * bandWidth
            : 0;
        var currentOpenWidth = Math.Clamp(cycle.FanOpenDurationSeconds / axisSeconds, 0, 1) * bandWidth;
        var currentCursorLeft = Math.Clamp(elapsedSeconds / axisSeconds, 0, 1) * bandWidth;
        var axisEndTime = cycle.StartTime.AddSeconds(axisSeconds);
        var originalDuty = Math.Clamp(originalFanOpenSeconds / Math.Max(originalCycleSeconds, 1), 0, 1);
        var currentDuty = Math.Clamp(cycle.FanOpenDurationSeconds / Math.Max(totalSeconds, 1), 0, 1);

        return new SimulationCycleBandViewModel(
            bandWidth,
            showOriginal,
            Math.Max(0, originalLaneWidth),
            Math.Max(0, originalOpenWidth),
            Math.Max(0, currentLaneWidth),
            Math.Max(0, currentOpenWidth),
            Math.Clamp(currentCursorLeft - (cursorWidth / 2), 0, Math.Max(0, bandWidth - cursorWidth)),
            Math.Clamp(currentCursorLeft - 28, 0, Math.Max(0, bandWidth - 56)),
            $"{cycle.StartTime:HH:mm:ss}",
            $"{tick.Timestamp:HH:mm:ss}",
            showOriginal
                ? $"{cycle.StartTime:HH:mm:ss} - {cycle.StartTime.AddSeconds(originalCycleSeconds):HH:mm:ss} | 占空比 {originalDuty:P0}"
                : string.Empty,
            $"{cycle.StartTime:HH:mm:ss} - {cycle.EndTime:HH:mm:ss} | 占空比 {currentDuty:P0}",
            $"{axisEndTime:HH:mm:ss}");
    }

    private static string FormatDurationDelta(int deltaSeconds)
    {
        if (deltaSeconds == 0)
        {
            return "不变";
        }

        return deltaSeconds < 0 ? $"提前 {Math.Abs(deltaSeconds)}s" : $"延后 {deltaSeconds}s";
    }

    private static string FormatSignedNumber(double delta)
    {
        if (Math.Abs(delta) < 0.005)
        {
            return "0";
        }

        return delta > 0 ? $"+{delta:0.##}" : $"{delta:0.##}";
    }

    private static IReadOnlyList<SimulationInletCardViewModel> BuildAirInletCards(EnvironmentControlTickResult tick)
    {
        var cycle = tick.CurrentCycle;
        if (cycle is null)
        {
            return [];
        }

        var inletCommands = cycle.Commands
            .Where(item => item.EquipmentType == ControlledEquipmentType.AirInlet)
            .GroupBy(item => item.EquipmentId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderBy(item => item.Timestamp).Last())
            .OrderBy(item => item.EquipmentId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (inletCommands.Count == 0)
        {
            return
            [
                new SimulationInletCardViewModel(
                    "AirInlet.Main",
                    cycle.AirInletOpeningPercent > 0 ? "开启" : "关闭",
                    $"{cycle.AirInletOpeningPercent:0.##}%",
                    $"{cycle.StartTime:HH:mm:ss}-{cycle.EndTime:HH:mm:ss}",
                    cycle.AirInletOpeningPercent > 0 ? "#E5F4F8" : "#F3F0EA",
                    cycle.AirInletOpeningPercent > 0 ? "#5BA7C2" : "#C9C0B3")
            ];
        }

        return inletCommands
            .Select(command =>
            {
                var opening = command.Value ?? cycle.AirInletOpeningPercent;
                var isOpen = opening > 0;
                return new SimulationInletCardViewModel(
                    command.EquipmentId,
                    isOpen ? "开启" : "关闭",
                    $"{opening:0.##}%",
                    $"{command.Timestamp:HH:mm:ss.fff} 调整",
                    isOpen ? "#E5F4F8" : "#F3F0EA",
                    isOpen ? "#5BA7C2" : "#C9C0B3");
            })
            .ToList();
    }

    private IReadOnlyList<SimulationFanZoneViewModel> BuildFanZones(EnvironmentControlTickResult tick)
    {
        var cycle = tick.CurrentCycle;
        if (cycle is null)
        {
            return [];
        }

        var selectedFixed = ResolveSelectedFixedFans(cycle);
        var selectedVariable = ResolveSelectedVariableFans(cycle);
        var activeFixed = ResolveActiveEquipmentIds(cycle.Commands, tick.Timestamp, ControlledEquipmentType.FixedFanGroup);
        var activeVariable = ResolveActiveEquipmentIds(cycle.Commands, tick.Timestamp, ControlledEquipmentType.VariableFanGroup);

        var sustainFans = CreateFixedFanCards(
            selectedFixed.TryGetValue(FanOperationMode.Sustain, out var sustain) ? sustain : [],
            activeFixed,
            "整周期常开");
        var alternateFans = CreateFixedFanCards(
            selectedFixed.TryGetValue(FanOperationMode.Alternately, out var alternate) ? alternate : [],
            activeFixed,
            $"交替运行 {cycle.AlternateRunCount} 台");
        var circulateFans = CreateFixedFanCards(
            selectedFixed.TryGetValue(FanOperationMode.Circulate, out var circulate) ? circulate : [],
            activeFixed,
            $"按开窗周期参与，当前档最短开机 {ResolveMinimumOpenDuration(cycle)}s");
        var variableFans = CreateVariableFanCards(selectedVariable, activeVariable, cycle);
        var closedFans = CreateClosedFanCards(
            selectedFixed.TryGetValue(FanOperationMode.Closed, out var closed) ? closed : []);

        return
        [
            new SimulationFanZoneViewModel("常开区", "定频风机整周期持续运行", sustainFans),
            new SimulationFanZoneViewModel("交替区", "按交替槽位轮换投入", alternateFans),
            new SimulationFanZoneViewModel("循环区", "按当前周期开机时长参与", circulateFans),
            new SimulationFanZoneViewModel("变频区", "展示变频风机实时频率", variableFans),
            new SimulationFanZoneViewModel("关闭区", "档位配置里标记为 Closed 的风机组", closedFans)
        ];
    }

    private Dictionary<FanOperationMode, IReadOnlyList<string>> ResolveSelectedFixedFans(EnvironmentControlCycle cycle)
    {
        if (cycle.Mode == VentilationMode.TransitionalVentilation)
        {
            var level = configuration.Ventilation.TransitionalLevels.FirstOrDefault(item =>
                string.Equals(item.LevelName, cycle.Level, StringComparison.OrdinalIgnoreCase));
            if (level is null)
            {
                return [];
            }

            return level.FanUnitList
                .Where(item => !string.IsNullOrWhiteSpace(item.Name))
                .GroupBy(item => item.OperationMode ?? FanOperationMode.Unknown)
                .ToDictionary(
                    group => group.Key,
                    group => (IReadOnlyList<string>)group
                        .Select(item => NormalizeEquipmentName(item.Name))
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                        .ToList());
        }

        var longitudinalLevel = configuration.Ventilation.LongitudinalLevels.FirstOrDefault(item =>
            string.Equals(item.LevelName, cycle.Level, StringComparison.OrdinalIgnoreCase));
        if (longitudinalLevel is null)
        {
            return [];
        }

        return new Dictionary<FanOperationMode, IReadOnlyList<string>>
        {
            [FanOperationMode.Sustain] = longitudinalLevel.VenFanUnitList
                .Select(item => item.Name)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(NormalizeEquipmentName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };
    }

    private IReadOnlyList<string> ResolveSelectedVariableFans(EnvironmentControlCycle cycle)
    {
        IEnumerable<string?> names = cycle.Mode == VentilationMode.TransitionalVentilation
            ? configuration.Ventilation.TransitionalLevels
                .FirstOrDefault(item => string.Equals(item.LevelName, cycle.Level, StringComparison.OrdinalIgnoreCase))
                ?.VariableFanUnitList
                .Select(item => item.Name ?? item.ModelName)
                ?? []
            : configuration.Ventilation.LongitudinalLevels
                .FirstOrDefault(item => string.Equals(item.LevelName, cycle.Level, StringComparison.OrdinalIgnoreCase))
                ?.VariableFanUnitList
                .Select(item => item.Name ?? item.ModelName)
                ?? [];

        var resolved = names
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return resolved.Count == 0
            ? variableFanCatalog
            : resolved;
    }

    private static IReadOnlyList<SimulationEquipmentCardViewModel> CreateFixedFanCards(
        IReadOnlyList<string> equipmentIds,
        IReadOnlySet<string> activeEquipmentIds,
        string detail)
    {
        return equipmentIds
            .Select(name =>
            {
                var isActive = activeEquipmentIds.Contains(name);
                return new SimulationEquipmentCardViewModel(
                    name,
                    isActive ? "运行" : "待命",
                    isActive ? "100%" : "0%",
                    detail,
                    isActive ? "#E7F4EC" : "#F4F1EB",
                    isActive ? "#4D8F64" : "#C9C0B3");
            })
            .ToList();
    }

    private static IReadOnlyList<SimulationEquipmentCardViewModel> CreateClosedFanCards(
        IReadOnlyList<string> equipmentIds)
    {
        return equipmentIds
            .Select(name => new SimulationEquipmentCardViewModel(
                name,
                "关闭",
                "Closed",
                "档位配置标记为 Closed",
                "#F2EFEB",
                "#C9C0B3"))
            .ToList();
    }

    private static IReadOnlyList<SimulationEquipmentCardViewModel> CreateVariableFanCards(
        IReadOnlyList<string> equipmentIds,
        IReadOnlySet<string> activeEquipmentIds,
        EnvironmentControlCycle cycle)
    {
        return equipmentIds
            .Select(name =>
            {
                var isActive = activeEquipmentIds.Contains(name) || cycle.VariableFanFrequency > 0;
                return new SimulationEquipmentCardViewModel(
                    name,
                    isActive ? "运行" : "待机",
                    isActive ? $"{cycle.VariableFanFrequency} Hz" : "0 Hz",
                    $"计划风量 {cycle.PlannedAirVolume:0.##}",
                    isActive ? "#F9E9E2" : "#F4F1EB",
                    isActive ? "#C66D43" : "#C9C0B3");
            })
            .ToList();
    }

    private static HashSet<string> ResolveActiveEquipmentIds(
        IReadOnlyList<ControlCommand> commands,
        DateTimeOffset timestamp,
        ControlledEquipmentType equipmentType)
    {
        return commands
            .Where(item => item.EquipmentType == equipmentType && item.Timestamp <= timestamp)
            .GroupBy(item => NormalizeEquipmentName(item.EquipmentId), StringComparer.OrdinalIgnoreCase)
            .Where(group =>
            {
                var latest = group.OrderBy(item => item.Timestamp).Last();
                return latest.CommandType switch
                {
                    ControlCommandType.TurnOn => true,
                    ControlCommandType.SetFrequency => (latest.Value ?? 0d) > 0,
                    ControlCommandType.SetOpening => (latest.Value ?? 0d) > 0,
                    _ => false
                };
            })
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string NormalizeEquipmentName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? string.Empty : name.Trim();

    private int ResolveMinimumOpenDuration(EnvironmentControlCycle cycle)
    {
        if (cycle.Mode != VentilationMode.TransitionalVentilation)
        {
            return cycle.FanOpenDurationSeconds;
        }

        return configuration.Ventilation.TransitionalLevels
            .FirstOrDefault(item => string.Equals(item.LevelName, cycle.Level, StringComparison.OrdinalIgnoreCase))
            ?.MinOpenDuration ?? cycle.FanOpenDurationSeconds;
    }
}

public sealed record SimulationCycleSnapshotResult(
    string VisualSummary,
    string KeyFacts,
    SimulationCycleBandViewModel? Band,
    IReadOnlyList<SimulationCycleMetricViewModel> Metrics,
    IReadOnlyList<SimulationInletCardViewModel> AirInletCards,
    IReadOnlyList<SimulationFanZoneViewModel> FanZones)
{
    public static SimulationCycleSnapshotResult Empty { get; } = new(
        "当前样本没有命中周期。",
        string.Empty,
        null,
        [],
        [],
        []);
}
