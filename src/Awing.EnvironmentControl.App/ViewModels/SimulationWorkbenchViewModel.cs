using System.Collections.ObjectModel;
using Awing.EnvironmentControl.Domain.Models;
using Awing.EnvironmentControl.Domain.Services;

namespace Awing.EnvironmentControl.App.ViewModels;

public sealed class SimulationWorkbenchViewModel : ViewModelBase
{
    private readonly EnvironmentControlConfiguration _configuration;
    private readonly EnvironmentSimulationEngine _engine;
    private EnvironmentSimulationSession _session;
    private double _playbackSpeed;
    private int _simulationStepSeconds;
    private int _planningCycleCount;
    private string _sessionSummary = string.Empty;
    private string _viewportSummary = string.Empty;
    private double _timelineWidth;
    private double _currentTimeMarkerLeft;
    private double _carryOverSteps;

    public SimulationWorkbenchViewModel(EnvironmentControlConfiguration configuration)
    {
        _configuration = configuration;
        _engine = new EnvironmentSimulationEngine();
        SimulationInput = ScenarioInputViewModel.FromScenario(EnvironmentControlScenarioFactory.CreateDefault(configuration));
        _playbackSpeed = 20;
        _simulationStepSeconds = 5;
        _planningCycleCount = 6;
        _session = CreateSession(SimulationInput.ToScenario());
        RebuildProjection();
    }

    public ScenarioInputViewModel SimulationInput { get; }

    public double PlaybackSpeed
    {
        get => _playbackSpeed;
        set => SetProperty(ref _playbackSpeed, Math.Max(0.25, value));
    }

    public int SimulationStepSeconds
    {
        get => _simulationStepSeconds;
        set => SetProperty(ref _simulationStepSeconds, Math.Max(1, value));
    }

    public int PlanningCycleCount
    {
        get => _planningCycleCount;
        set => SetProperty(ref _planningCycleCount, Math.Max(1, value));
    }

    public string SessionSummary
    {
        get => _sessionSummary;
        private set => SetProperty(ref _sessionSummary, value);
    }

    public string ViewportSummary
    {
        get => _viewportSummary;
        private set => SetProperty(ref _viewportSummary, value);
    }

    public double TimelineWidth
    {
        get => _timelineWidth;
        private set => SetProperty(ref _timelineWidth, value);
    }

    public double CurrentTimeMarkerLeft
    {
        get => _currentTimeMarkerLeft;
        private set => SetProperty(ref _currentTimeMarkerLeft, value);
    }

    public ObservableCollection<SimulationKeyValueRowViewModel> SummaryRows { get; } = [];
    public ObservableCollection<SimulationTimelineBarViewModel> AirVolumeBars { get; } = [];
    public ObservableCollection<SimulationTimelineBandViewModel> ModeBands { get; } = [];
    public ObservableCollection<SimulationTimelineBandViewModel> CycleBands { get; } = [];
    public ObservableCollection<SimulationTimelineMarkerViewModel> CommandMarkers { get; } = [];
    public ObservableCollection<SimulationTimelineMarkerViewModel> TickMarkers { get; } = [];
    public ObservableCollection<SimulationEventRowViewModel> EventRows { get; } = [];

    public bool IsRunning => _session.Status == EnvironmentSimulationStatus.Running;
    public bool IsStopped => _session.Status == EnvironmentSimulationStatus.Stopped;

    public void Start()
    {
        _session.Status = EnvironmentSimulationStatus.Running;
        RaiseSessionFlags();
        RebuildProjection();
    }

    public void Pause()
    {
        _session.Status = EnvironmentSimulationStatus.Paused;
        RaiseSessionFlags();
        RebuildProjection();
    }

    public void Reset()
    {
        _carryOverSteps = 0;
        _session = CreateSession(SimulationInput.ToScenario());
        RaiseSessionFlags();
        RebuildProjection();
    }

    public void ApplyInput()
    {
        var currentTime = _session.TimeSource.CurrentTime;
        _session.InputSource.Update(SimulationInput.ToScenario());
        _session.TimeSource.Set(currentTime);
        RebuildProjection();
    }

    public void StepOnce()
    {
        EnsureSessionOptions();
        _engine.Step(_session);
        _session.Status = EnvironmentSimulationStatus.Paused;
        RaiseSessionFlags();
        RebuildProjection();
    }

    public void Advance(TimeSpan realElapsed)
    {
        if (_session.Status != EnvironmentSimulationStatus.Running)
        {
            return;
        }

        EnsureSessionOptions();

        var simulationSeconds = realElapsed.TotalSeconds * PlaybackSpeed;
        var rawSteps = simulationSeconds / _session.Options.SimulationStep.TotalSeconds;
        _carryOverSteps += rawSteps;
        var steps = (int)Math.Floor(_carryOverSteps);
        if (steps <= 0)
        {
            return;
        }

        _carryOverSteps -= steps;

        for (var index = 0; index < steps; index++)
        {
            _engine.Step(_session);
        }

        RebuildProjection();
    }

    private EnvironmentSimulationSession CreateSession(EnvironmentControlScenario scenario)
    {
        var startTime = DateTimeOffset.Now;
        var session = _engine.CreateSession(
            _configuration,
            scenario,
            new EnvironmentSimulationOptions
            {
                StartTime = startTime,
                SimulationStep = TimeSpan.FromSeconds(SimulationStepSeconds),
                PlaybackSpeed = PlaybackSpeed,
                PlanningCycleCount = PlanningCycleCount,
                FreezeLeadTime = TimeSpan.FromSeconds(15),
                AirInletLeadTime = TimeSpan.FromSeconds(5),
                MaxHistoryEntries = 720
            });

        return session;
    }

    private void EnsureSessionOptions()
    {
        var currentScenario = SimulationInput.ToScenario();
        _session.InputSource.Update(currentScenario);
        _session.Options = new EnvironmentSimulationOptions
        {
            StartTime = _session.Options.StartTime,
            SimulationStep = TimeSpan.FromSeconds(SimulationStepSeconds),
            PlaybackSpeed = PlaybackSpeed,
            PlanningCycleCount = PlanningCycleCount,
            FreezeLeadTime = _session.Options.FreezeLeadTime,
            AirInletLeadTime = _session.Options.AirInletLeadTime,
            MaxHistoryEntries = _session.Options.MaxHistoryEntries
        };
    }

    private void RebuildProjection()
    {
        var history = _session.TickHistory.OrderBy(item => item.Timestamp).ToList();
        var lastTick = _session.LastTickResult;
        var now = _session.TimeSource.CurrentTime;
        var cycles = lastTick?.PlannedCycles.OrderBy(item => item.StartTime).ToList() ?? [];
        var start = history.FirstOrDefault()?.Timestamp ?? cycles.FirstOrDefault()?.StartTime ?? now;
        var end = cycles.LastOrDefault()?.EndTime ?? history.LastOrDefault()?.Timestamp.Add(_session.Options.SimulationStep) ?? now.AddMinutes(2);

        if (end <= start)
        {
            end = start.AddMinutes(2);
        }

        var totalSeconds = Math.Max(30, (end - start).TotalSeconds);
        const double pixelsPerSecond = 4;
        TimelineWidth = Math.Max(960, totalSeconds * pixelsPerSecond);
        CurrentTimeMarkerLeft = Project(start, now, pixelsPerSecond);

        Replace(
            SummaryRows,
            BuildSummaryRows(lastTick, now));
        Replace(
            AirVolumeBars,
            BuildAirVolumeBars(history, start, pixelsPerSecond));
        Replace(
            ModeBands,
            BuildModeBands(history, start, pixelsPerSecond));
        Replace(
            CycleBands,
            BuildCycleBands(cycles, start, pixelsPerSecond));
        Replace(
            CommandMarkers,
            BuildCommandMarkers(cycles.SelectMany(item => item.Commands).ToList(), start, pixelsPerSecond));
        Replace(
            TickMarkers,
            history.Select(item => new SimulationTimelineMarkerViewModel(
                Project(start, item.Timestamp, pixelsPerSecond),
                "#34495E",
                $"{item.Timestamp:HH:mm:ss}",
                $"Tick {item.Timestamp:HH:mm:ss}")));
        Replace(
            EventRows,
            BuildEventRows(history));

        SessionSummary =
            $"状态 {_session.Status}，模拟时间 {_session.TimeSource.CurrentTime:yyyy-MM-dd HH:mm:ss}，步长 {SimulationStepSeconds}s，倍速 {PlaybackSpeed:0.##}x，历史 {_session.TickHistory.Count} 笔。";
        ViewportSummary =
            $"视窗 {start:HH:mm:ss} - {end:HH:mm:ss}，覆盖 {(end - start).TotalMinutes:0.##} 分钟，当前指针 {_session.TimeSource.CurrentTime:HH:mm:ss}。";
    }

    private IReadOnlyList<SimulationKeyValueRowViewModel> BuildSummaryRows(EnvironmentControlTickResult? tick, DateTimeOffset now)
    {
        if (tick is null)
        {
            return
            [
                new SimulationKeyValueRowViewModel("当前时间", now.ToString("yyyy-MM-dd HH:mm:ss")),
                new SimulationKeyValueRowViewModel("运行状态", _session.Status.ToString()),
                new SimulationKeyValueRowViewModel("说明", "尚未执行 Tick，可先单步或启动模拟")
            ];
        }

        var cycle = tick.CurrentCycle;
        return
        [
            new SimulationKeyValueRowViewModel("当前时间", now.ToString("yyyy-MM-dd HH:mm:ss")),
            new SimulationKeyValueRowViewModel("运行状态", _session.Status.ToString()),
            new SimulationKeyValueRowViewModel("模式", tick.Mode.ToString()),
            new SimulationKeyValueRowViewModel("档位", tick.Level ?? "-"),
            new SimulationKeyValueRowViewModel("执行阶段", tick.ExecutionPhase.ToString()),
            new SimulationKeyValueRowViewModel("需求风量", FormatNumber(tick.DemandAirVolume)),
            new SimulationKeyValueRowViewModel("计划风量", FormatNumber(tick.PlannedAirVolume)),
            new SimulationKeyValueRowViewModel("当前周期", cycle is null ? "-" : $"{cycle.CycleSequence} ({cycle.StartTime:HH:mm:ss}-{cycle.EndTime:HH:mm:ss})"),
            new SimulationKeyValueRowViewModel("小窗开度", cycle is null ? "-" : $"{cycle.AirInletOpeningPercent:0.##}%"),
            new SimulationKeyValueRowViewModel("变频频率", cycle is null ? "-" : $"{cycle.VariableFanFrequency}Hz"),
            new SimulationKeyValueRowViewModel("原因", tick.Reason ?? "-")
        ];
    }

    private static IReadOnlyList<SimulationTimelineBarViewModel> BuildAirVolumeBars(
        IReadOnlyList<EnvironmentControlTickResult> history,
        DateTimeOffset start,
        double pixelsPerSecond)
    {
        if (history.Count == 0)
        {
            return [];
        }

        var maxVolume = history
            .SelectMany(item => new[] { item.DemandAirVolume ?? 0, item.PlannedAirVolume ?? 0 })
            .DefaultIfEmpty(0)
            .Max();
        var normalizer = maxVolume <= 0 ? 1 : maxVolume;
        var result = new List<SimulationTimelineBarViewModel>(history.Count);

        for (var index = 0; index < history.Count; index++)
        {
            var tick = history[index];
            var nextTime = index < history.Count - 1
                ? history[index + 1].Timestamp
                : tick.Timestamp.AddSeconds(5);
            var width = Math.Max(6, (nextTime - tick.Timestamp).TotalSeconds * pixelsPerSecond);
            var demandHeight = 18 + ((tick.DemandAirVolume ?? 0) / normalizer * 90);
            var plannedHeight = 12 + ((tick.PlannedAirVolume ?? 0) / normalizer * 90);
            var left = Project(start, tick.Timestamp, pixelsPerSecond);

            result.Add(new SimulationTimelineBarViewModel(
                left,
                width,
                demandHeight,
                "#D96C06",
                $"需求 {FormatNumber(tick.DemandAirVolume)}",
                $"{tick.Timestamp:HH:mm:ss} 需求风量 {FormatNumber(tick.DemandAirVolume)}"));
            result.Add(new SimulationTimelineBarViewModel(
                left,
                Math.Max(4, width - 2),
                plannedHeight,
                "#2E8B57",
                $"计划 {FormatNumber(tick.PlannedAirVolume)}",
                $"{tick.Timestamp:HH:mm:ss} 计划风量 {FormatNumber(tick.PlannedAirVolume)}"));
        }

        return result;
    }

    private static IReadOnlyList<SimulationTimelineBandViewModel> BuildModeBands(
        IReadOnlyList<EnvironmentControlTickResult> history,
        DateTimeOffset start,
        double pixelsPerSecond)
    {
        if (history.Count == 0)
        {
            return [];
        }

        var result = new List<SimulationTimelineBandViewModel>(history.Count);
        for (var index = 0; index < history.Count; index++)
        {
            var tick = history[index];
            var nextTime = index < history.Count - 1
                ? history[index + 1].Timestamp
                : tick.Timestamp.AddSeconds(5);
            result.Add(
                new SimulationTimelineBandViewModel(
                    Project(start, tick.Timestamp, pixelsPerSecond),
                    Math.Max(10, (nextTime - tick.Timestamp).TotalSeconds * pixelsPerSecond),
                    ResolveModeColor(tick.Mode),
                    $"{tick.Mode} / {tick.Level ?? "-"}",
                    $"{tick.Timestamp:HH:mm:ss} {tick.Mode} / {tick.Level ?? "-"} / {tick.ExecutionPhase}"));
        }

        return result;
    }

    private static IReadOnlyList<SimulationTimelineBandViewModel> BuildCycleBands(
        IReadOnlyList<EnvironmentControlCycle> cycles,
        DateTimeOffset start,
        double pixelsPerSecond) =>
        cycles
            .Select(cycle => new SimulationTimelineBandViewModel(
                Project(start, cycle.StartTime, pixelsPerSecond),
                Math.Max(12, (cycle.EndTime - cycle.StartTime).TotalSeconds * pixelsPerSecond),
                cycle.IsFrozen ? "#7F8C8D" : "#5DADE2",
                $"#{cycle.CycleSequence}",
                $"周期 {cycle.CycleSequence} {cycle.StartTime:HH:mm:ss}-{cycle.EndTime:HH:mm:ss} {(cycle.IsFrozen ? "冻结" : "可重规划")}"))
            .ToList();

    private static IReadOnlyList<SimulationTimelineMarkerViewModel> BuildCommandMarkers(
        IReadOnlyList<ControlCommand> commands,
        DateTimeOffset start,
        double pixelsPerSecond) =>
        commands
            .OrderBy(item => item.Timestamp)
            .Select(command => new SimulationTimelineMarkerViewModel(
                Project(start, command.Timestamp, pixelsPerSecond),
                ResolveCommandColor(command.EquipmentType),
                command.EquipmentId,
                $"{command.Timestamp:HH:mm:ss} {command.EquipmentId} {command.CommandType} {FormatNumber(command.Value)} {command.Unit}".Trim()))
            .ToList();

    private static IReadOnlyList<SimulationEventRowViewModel> BuildEventRows(IReadOnlyList<EnvironmentControlTickResult> history) =>
        history
            .SelectMany(item => item.Events)
            .OrderByDescending(item => item.Timestamp)
            .Take(24)
            .Select(item => new SimulationEventRowViewModel(
                item.Timestamp.ToString("HH:mm:ss"),
                item.Type.ToString(),
                item.Label ?? "-",
                item.Details ?? "-"))
            .ToList();

    private static double Project(DateTimeOffset start, DateTimeOffset value, double pixelsPerSecond) =>
        Math.Max(0, (value - start).TotalSeconds * pixelsPerSecond);

    private void RaiseSessionFlags()
    {
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsStopped));
    }

    private static string ResolveModeColor(VentilationMode mode) =>
        mode switch
        {
            VentilationMode.MiniVentilation => "#7DCEA0",
            VentilationMode.TransitionalVentilation => "#F5B041",
            VentilationMode.LongitudinalVentilation => "#EC7063",
            _ => "#95A5A6"
        };

    private static string ResolveCommandColor(ControlledEquipmentType equipmentType) =>
        equipmentType switch
        {
            ControlledEquipmentType.AirInlet => "#1F618D",
            ControlledEquipmentType.VariableFanGroup => "#884EA0",
            ControlledEquipmentType.FixedFanGroup => "#117864",
            _ => "#566573"
        };

    private static string FormatNumber(double? value) => value?.ToString("0.##") ?? "-";

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> values)
    {
        target.Clear();
        foreach (var value in values)
        {
            target.Add(value);
        }
    }
}

public sealed record SimulationKeyValueRowViewModel(string Name, string Value);

public sealed record SimulationTimelineBarViewModel(
    double Left,
    double Width,
    double Height,
    string Fill,
    string Label,
    string ToolTip);

public sealed record SimulationTimelineBandViewModel(
    double Left,
    double Width,
    string Fill,
    string Label,
    string ToolTip);

public sealed record SimulationTimelineMarkerViewModel(
    double Left,
    string Fill,
    string Label,
    string ToolTip);

public sealed record SimulationEventRowViewModel(
    string Time,
    string Type,
    string Label,
    string Details);
