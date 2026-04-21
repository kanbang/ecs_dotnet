using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Awing.EnvironmentControl.App.ViewModels;
using LiveChartsCore;
using ScottPlot;
using ScottPlot.Avalonia;

namespace Awing.EnvironmentControl.App.Views;

public partial class TimelineChartsView : UserControl
{
    private static readonly TimeSpan PanThrottle = TimeSpan.FromMilliseconds(40);
    private const string ChineseFontName = "Microsoft YaHei UI";
    private static readonly Color AxisTextColor = Color.FromHex("#5F5142");
    private const float UnifiedLeftAxisSize = 104f;
    private static readonly Color CurrentTimeLineColor = Color.FromHex("#B42318");
    private static readonly Color FrozenCycleBoundaryColor = Color.FromHex("#7A3E9D");
    private static readonly Color PlannedCycleBoundaryColor = Color.FromHex("#6B5B4D");

    private readonly AvaPlot[] _plots;
    private readonly PlotCache _airVolumeCache = new();
    private readonly PlotCache _environmentCache = new();
    private readonly PlotCache _modeCache = new();
    private readonly PlotCache _levelCache = new();
    private readonly PlotCache _actionCache = new();

    private SimulationWorkbenchViewModel? _viewModel;
    private bool _isSubscribed;
    private bool _isPanning;
    private Point _lastPointerPosition;
    private DateTime _lastPanAppliedAtUtc;

    public TimelineChartsView()
    {
        InitializeComponent();

        _plots = [AirVolumePlot, EnvironmentPlot, ModePlot, LevelPlot, ActionPlot];
        foreach (var plot in _plots)
        {
            plot.UserInputProcessor.Disable();
        }

        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) => AttachToCurrentViewModel();
        SizeChanged += (_, _) => RefreshViewportOnly();
        DetachedFromVisualTree += (_, _) => DetachFromCurrentViewModel();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        AttachToCurrentViewModel();
    }

    private void OnSummaryRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateCurrentTimeCursor();
        RefreshViewportOnly();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null)
        {
            return;
        }

        if (IsViewportProperty(e.PropertyName))
        {
            RefreshViewportOnly();
            return;
        }

        if (IsDataProperty(e.PropertyName))
        {
            UpdateDataPlots(e.PropertyName);
        }
    }

    private static bool IsViewportProperty(string propertyName)
    {
        return propertyName is nameof(SimulationWorkbenchViewModel.TimelineZoom)
            or nameof(SimulationWorkbenchViewModel.TimelineViewStartLocal)
            or nameof(SimulationWorkbenchViewModel.TimelineViewEndLocal);
    }

    private static bool IsDataProperty(string propertyName)
    {
        return propertyName is nameof(SimulationWorkbenchViewModel.AirVolumeSeries)
            or nameof(SimulationWorkbenchViewModel.EnvironmentSeries)
            or nameof(SimulationWorkbenchViewModel.ModeSeries)
            or nameof(SimulationWorkbenchViewModel.LevelSeries)
            or nameof(SimulationWorkbenchViewModel.ActionSeries)
            or nameof(SimulationWorkbenchViewModel.AirVolumeDemandPoints)
            or nameof(SimulationWorkbenchViewModel.AirVolumeExecutedPoints)
            or nameof(SimulationWorkbenchViewModel.AirVolumePlannedPoints)
            or nameof(SimulationWorkbenchViewModel.TimelineCycleBoundaries);
    }

    private void UpdateDataPlots(string propertyName)
    {
        if (_viewModel is null)
        {
            ResetCaches();
            RebuildAllPlots();
            return;
        }

        switch (propertyName)
        {
            case nameof(SimulationWorkbenchViewModel.AirVolumeSeries):
            case nameof(SimulationWorkbenchViewModel.AirVolumeDemandPoints):
            case nameof(SimulationWorkbenchViewModel.AirVolumeExecutedPoints):
            case nameof(SimulationWorkbenchViewModel.AirVolumePlannedPoints):
                UpdateAirVolumePlot();
                break;

            case nameof(SimulationWorkbenchViewModel.EnvironmentSeries):
                UpdateEnvironmentPlot();
                break;

            case nameof(SimulationWorkbenchViewModel.ModeSeries):
                UpdateModePlot();
                break;

            case nameof(SimulationWorkbenchViewModel.LevelSeries):
                UpdateLevelPlot();
                break;

            case nameof(SimulationWorkbenchViewModel.ActionSeries):
                UpdateActionPlot();
                break;

            case nameof(SimulationWorkbenchViewModel.TimelineCycleBoundaries):
                // Boundary changes affect all plots.
                RebuildAllPlots();
                return;
        }

        UpdateCurrentTimeCursor();
        RefreshViewportOnly();
    }

    private void AttachToCurrentViewModel()
    {
        var nextViewModel = DataContext as SimulationWorkbenchViewModel;

        if (!ReferenceEquals(_viewModel, nextViewModel))
        {
            Unsubscribe(clearViewModel: true);
            _viewModel = nextViewModel;
            ResetCaches();
        }

        if (_viewModel is not null && !_isSubscribed)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.SummaryRows.CollectionChanged += OnSummaryRowsChanged;
            _isSubscribed = true;
        }

        RebuildAllPlots();
    }

    private void DetachFromCurrentViewModel() => Unsubscribe(clearViewModel: false);

    private void Unsubscribe(bool clearViewModel)
    {
        if (_viewModel is not null && _isSubscribed)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.SummaryRows.CollectionChanged -= OnSummaryRowsChanged;
            _isSubscribed = false;
        }

        if (clearViewModel)
        {
            _viewModel = null;
        }
    }

    private void ResetCaches()
    {
        _airVolumeCache.Reset();
        _environmentCache.Reset();
        _modeCache.Reset();
        _levelCache.Reset();
        _actionCache.Reset();
    }

    private void RebuildAllPlots()
    {
        BuildAirVolumePlot(forceRebuild: true);
        BuildEnvironmentPlot(forceRebuild: true);
        BuildModePlot(forceRebuild: true);
        BuildLevelPlot(forceRebuild: true);
        BuildActionPlot(forceRebuild: true);
        UpdateCurrentTimeCursor();
        ApplyRuntimeLineLabelStyles();
        RefreshViewportOnly();
    }

    private void UpdateAirVolumePlot() => BuildAirVolumePlot(forceRebuild: false);

    private void UpdateEnvironmentPlot() => BuildEnvironmentPlot(forceRebuild: false);

    private void UpdateModePlot() => BuildModePlot(forceRebuild: false);

    private void UpdateLevelPlot() => BuildLevelPlot(forceRebuild: false);

    private void UpdateActionPlot() => BuildActionPlot(forceRebuild: false);

    private void BuildAirVolumePlot(bool forceRebuild)
    {
        if (_viewModel is null)
        {
            PreparePlot(AirVolumePlot, _airVolumeCache, "风量");
            ConfigureNumericAxis(AirVolumePlot.Plot, [], minFloor: 0, showAxis: true);
            return;
        }

        var demand = ToCoordinates(_viewModel.AirVolumeDemandPoints);
        var executed = ToCoordinates(_viewModel.AirVolumeExecutedPoints);
        var planned = ToCoordinates(_viewModel.AirVolumePlannedPoints);
        var cycleSnapshot = ToCycleSnapshot(_viewModel.TimelineCycleBoundaries);

        if (forceRebuild
            || !_airVolumeCache.IsInitialized
            || !TrySyncSeries(_airVolumeCache, "需求曲线", demand, lineWidth: 3.2f, markerSize: 4f, markerOnly: false)
            || !TrySyncSeries(_airVolumeCache, "执行曲线", executed, lineWidth: 3.2f, markerSize: 4f, markerOnly: false)
            || !TrySyncSeries(_airVolumeCache, "未来规划", planned, lineWidth: 3.6f, markerSize: 0f, markerOnly: false)
            || !TrySyncCycleBoundaries(_airVolumeCache, cycleSnapshot))
        {
            PreparePlot(AirVolumePlot, _airVolumeCache, "风量");
            AddOrReplaceSeries(_airVolumeCache, "需求曲线", demand, 3.2f, 4f, markerOnly: false);
            AddOrReplaceSeries(_airVolumeCache, "执行曲线", executed, 3.2f, 4f, markerOnly: false);
            AddOrReplaceSeries(_airVolumeCache, "未来规划", planned, 3.6f, 0f, markerOnly: false);
            AddCycleBoundaries(_airVolumeCache, cycleSnapshot);
        }

        ConfigureNumericAxis(
            AirVolumePlot.Plot,
            demand.Select(x => x.Y)
                .Concat(executed.Select(x => x.Y))
                .Concat(planned.Select(x => x.Y)),
            minFloor: 0,
            showAxis: true);
        SyncOverlayStrokes(_airVolumeCache);
    }

    private void BuildModePlot(bool forceRebuild)
    {
        var plot = ModePlot.Plot;
        var snapshots = ExtractSnapshots(_viewModel?.ModeSeries);
        var cycleSnapshot = ToCycleSnapshot(_viewModel?.TimelineCycleBoundaries);

        if (forceRebuild
            || !_modeCache.IsInitialized
            || !TrySyncSeriesCollection(_modeCache, snapshots, markerOnly: false)
            || !TrySyncCycleBoundaries(_modeCache, cycleSnapshot))
        {
            PreparePlot(ModePlot, _modeCache, "模式");
            AddSeriesCollection(_modeCache, snapshots, markerOnly: false);
            AddCycleBoundaries(_modeCache, cycleSnapshot);
        }

        ConfigureDiscreteAxis(plot, min: 0.5, max: 3.5, ticks: [1, 2, 3], labels: ["最小", "过渡", "纵向"]);
        SyncOverlayStrokes(_modeCache);
    }

    private void BuildEnvironmentPlot(bool forceRebuild)
    {
        var plot = EnvironmentPlot.Plot;
        var snapshots = ExtractSnapshots(_viewModel?.EnvironmentSeries);
        var cycleSnapshot = ToCycleSnapshot(_viewModel?.TimelineCycleBoundaries);

        if (forceRebuild
            || !_environmentCache.IsInitialized
            || !TrySyncSeriesCollection(_environmentCache, snapshots, markerOnly: false)
            || !TrySyncCycleBoundaries(_environmentCache, cycleSnapshot))
        {
            PreparePlot(EnvironmentPlot, _environmentCache, "环境");
            AddSeriesCollection(_environmentCache, snapshots, markerOnly: false);
            AddCycleBoundaries(_environmentCache, cycleSnapshot);
        }

        ConfigureNumericAxis(plot, snapshots.SelectMany(x => x.Points.Select(p => p.Y)), minFloor: -20, showAxis: true);
        SyncOverlayStrokes(_environmentCache);
    }

    private void BuildLevelPlot(bool forceRebuild)
    {
        var plot = LevelPlot.Plot;
        var snapshots = ExtractSnapshots(_viewModel?.LevelSeries);
        var cycleSnapshot = ToCycleSnapshot(_viewModel?.TimelineCycleBoundaries);

        if (forceRebuild
            || !_levelCache.IsInitialized
            || !TrySyncSeriesCollection(_levelCache, snapshots, markerOnly: false)
            || !TrySyncCycleBoundaries(_levelCache, cycleSnapshot))
        {
            PreparePlot(LevelPlot, _levelCache, "档位");
            AddSeriesCollection(_levelCache, snapshots, markerOnly: false);
            AddCycleBoundaries(_levelCache, cycleSnapshot);
        }

        ConfigureNumericAxis(plot, snapshots.SelectMany(x => x.Points.Select(p => p.Y)), minFloor: 0, showAxis: true);
        SyncOverlayStrokes(_levelCache);
    }

    private void BuildActionPlot(bool forceRebuild)
    {
        var plot = ActionPlot.Plot;
        var snapshots = ExtractSnapshots(_viewModel?.ActionSeries);
        var cycleSnapshot = ToCycleSnapshot(_viewModel?.TimelineCycleBoundaries);

        if (forceRebuild
            || !_actionCache.IsInitialized
            || !TrySyncSeriesCollection(_actionCache, snapshots, markerOnly: true)
            || !TrySyncCycleBoundaries(_actionCache, cycleSnapshot))
        {
            PreparePlot(ActionPlot, _actionCache, "动作");
            AddSeriesCollection(_actionCache, snapshots, markerOnly: true);
            AddCycleBoundaries(_actionCache, cycleSnapshot);
        }

        ConfigureDiscreteAxis(plot, min: 0.5, max: 5.5, ticks: [1, 2, 3, 4, 5], labels: ["变频", "定速开", "定速关", "风窗开大", "风窗关小"]);
        SyncOverlayStrokes(_actionCache);
    }

    private static void PreparePlot(AvaPlot plotControl, PlotCache cache, string leftAxisTitle)
    {
        var plot = plotControl.Plot;
        cache.Plot = plot;
        plot.Clear();
        plot.Axes.DateTimeTicksBottom();
        plot.HideGrid();
        plot.ShowLegend(Alignment.UpperRight);
        ApplyPlotStyle(plot);
        SetLeftAxisTitle(plot, leftAxisTitle);
        cache.ResetRuntime();
        cache.IsInitialized = true;
    }

    private void ApplyRuntimeLineLabelStyles()
    {
        ApplyRuntimeLineLabelStyles(_airVolumeCache);
        ApplyRuntimeLineLabelStyles(_environmentCache);
        ApplyRuntimeLineLabelStyles(_modeCache);
        ApplyRuntimeLineLabelStyles(_levelCache);
        ApplyRuntimeLineLabelStyles(_actionCache);
    }

    private static void ApplyRuntimeLineLabelStyles(PlotCache cache)
    {
        if (!cache.IsInitialized)
        {
            return;
        }

        if (cache.CurrentTimeCursor is not null)
        {
            ApplyLineLabelStyle(cache.CurrentTimeCursor, Colors.White, CurrentTimeLineColor, 12f);
        }

        if (cache.CurrentTimeStroke is not null)
        {
            ApplyStrokeStyle(cache.CurrentTimeStroke.Scatter, CurrentTimeLineColor, 3.2f, LinePattern.Solid);
        }

        for (var i = 0; i < cache.CycleBoundaryLines.Count; i++)
        {
            var line = cache.CycleBoundaryLines[i];
            var color = cache.CycleBoundaries[i].IsFrozen
                ? FrozenCycleBoundaryColor
                : PlannedCycleBoundaryColor;
            ApplyLineLabelStyle(line, Colors.White, color, 11f);

            if (i < cache.CycleBoundaryStrokes.Count)
            {
                ApplyStrokeStyle(
                    cache.CycleBoundaryStrokes[i].Scatter,
                    color,
                    cache.CycleBoundaries[i].IsFrozen ? 2.8f : 2.4f,
                    LinePattern.Solid);
            }
        }
    }

    private void RefreshViewportOnly()
    {
        ApplyViewport(AirVolumePlot.Plot);
        ApplyViewport(EnvironmentPlot.Plot);
        ApplyViewport(ModePlot.Plot);
        ApplyViewport(LevelPlot.Plot);
        ApplyViewport(ActionPlot.Plot);

        foreach (var plot in _plots)
        {
            plot.Refresh();
        }
    }

    private void UpdateCurrentTimeCursor()
    {
        UpdateCurrentTimeCursor(_airVolumeCache);
        UpdateCurrentTimeCursor(_environmentCache);
        UpdateCurrentTimeCursor(_modeCache);
        UpdateCurrentTimeCursor(_levelCache);
        UpdateCurrentTimeCursor(_actionCache);
    }

    private void UpdateCurrentTimeCursor(PlotCache cache)
    {
        if (!cache.IsInitialized || _viewModel is null)
        {
            return;
        }

        var currentTimeText = _viewModel.SummaryRows.FirstOrDefault(x => x.Name == "模拟时间")?.Value
            ?? _viewModel.SummaryRows.FirstOrDefault(x => x.Name == "当前时间")?.Value;
        if (!DateTime.TryParse(currentTimeText, out var currentTime))
        {
            return;
        }

        var position = currentTime.ToOADate();
        if (cache.CurrentTimeCursor is null)
        {
            cache.CurrentTimeCursor = cache.Plot.Add.VerticalLine(position);
        }

        TrySetProperty(cache.CurrentTimeCursor, "X", position);
        TrySetProperty(cache.CurrentTimeCursor, "Position", position);
        ApplyVerticalLineStyle(cache.CurrentTimeCursor, CurrentTimeLineColor, 3.2f, LinePattern.Solid);
        cache.CurrentTimeStroke = UpsertVerticalStroke(
            cache.Plot,
            cache.CurrentTimeStroke,
            position,
            CurrentTimeLineColor,
            3.2f,
            LinePattern.Solid);
        ApplyLineLabelStyle(cache.CurrentTimeCursor, Colors.White, CurrentTimeLineColor, 12f);
        cache.CurrentTimeCursor.Text = $"当前 {currentTime:HH:mm:ss}";
    }

    private static List<Coordinates> ToCoordinates(IReadOnlyList<SimulationTimelinePoint> points)
    {
        var result = new List<Coordinates>(points.Count);
        foreach (var point in points)
        {
            result.Add(new Coordinates(point.Time.ToOADate(), point.Value));
        }

        return result;
    }

    private static List<CycleBoundarySnapshot> ToCycleSnapshot(IReadOnlyList<SimulationCycleBoundaryViewModel>? cycles)
    {
        if (cycles is null || cycles.Count == 0)
        {
            return [];
        }

        var result = new List<CycleBoundarySnapshot>(cycles.Count);
        foreach (var cycle in cycles)
        {
            result.Add(new CycleBoundarySnapshot(cycle.Sequence, cycle.StartTime.ToOADate(), cycle.IsFrozen));
        }

        return result;
    }

    private static bool TrySyncSeriesCollection(PlotCache cache, IReadOnlyList<SeriesSnapshot> snapshots, bool markerOnly)
    {
        if (cache.Series.Count != snapshots.Count)
        {
            return false;
        }

        foreach (var snapshot in snapshots)
        {
            if (!TrySyncSeries(cache, snapshot.Name, snapshot.Points, 2.6f, markerOnly ? 8f : 0f, markerOnly))
            {
                return false;
            }
        }

        return true;
    }

    private static void AddSeriesCollection(PlotCache cache, IReadOnlyList<SeriesSnapshot> snapshots, bool markerOnly)
    {
        foreach (var snapshot in snapshots)
        {
            AddOrReplaceSeries(cache, snapshot.Name, snapshot.Points, 2.6f, markerOnly ? 8f : 0f, markerOnly);
        }
    }

    private static bool TrySyncSeries(
        PlotCache cache,
        string name,
        IReadOnlyList<Coordinates> incoming,
        float lineWidth,
        float markerSize,
        bool markerOnly)
    {
        if (!cache.Series.TryGetValue(name, out var state))
        {
            return false;
        }

        if (!CanAppendOnly(state.Points, incoming))
        {
            return false;
        }

        AppendPoints(state.Points, incoming, state.Points.Count);
        ApplyScatterStyle(state.Scatter, name, lineWidth, markerSize, markerOnly);
        return true;
    }

    private static void AddOrReplaceSeries(
        PlotCache cache,
        string name,
        IReadOnlyList<Coordinates> points,
        float lineWidth,
        float markerSize,
        bool markerOnly)
    {
        var list = new List<Coordinates>(points.Count);
        AppendPoints(list, points, 0);

        var scatter = cache.Plot.Add.Scatter(list);
        ApplyScatterStyle(scatter, name, lineWidth, markerSize, markerOnly);
        cache.Series[name] = new SeriesState(name, list, scatter);
    }

    private static void ApplyScatterStyle(dynamic scatter, string name, float lineWidth, float markerSize, bool markerOnly)
    {
        scatter.LegendText = name;
        scatter.Color = GetColor(name);
        scatter.LineWidth = markerOnly ? 0 : lineWidth;
        scatter.MarkerSize = markerSize;
    }

    private static bool CanAppendOnly(IReadOnlyList<Coordinates> existing, IReadOnlyList<Coordinates> incoming)
    {
        if (incoming.Count < existing.Count)
        {
            return false;
        }

        for (var i = 0; i < existing.Count; i++)
        {
            if (!CoordinatesEqual(existing[i], incoming[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static void AppendPoints(List<Coordinates> target, IReadOnlyList<Coordinates> source, int startIndex)
    {
        for (var i = startIndex; i < source.Count; i++)
        {
            target.Add(source[i]);
        }
    }

    private static bool CoordinatesEqual(Coordinates left, Coordinates right)
    {
        return left.X.Equals(right.X) && left.Y.Equals(right.Y);
    }

    private static bool TrySyncCycleBoundaries(PlotCache cache, IReadOnlyList<CycleBoundarySnapshot> incoming)
    {
        if (cache.CycleBoundaries.Count > incoming.Count)
        {
            return false;
        }

        for (var i = 0; i < cache.CycleBoundaries.Count; i++)
        {
            if (!cache.CycleBoundaries[i].Matches(incoming[i]))
            {
                return false;
            }
        }

        for (var i = cache.CycleBoundaries.Count; i < incoming.Count; i++)
        {
            var snapshot = incoming[i];
            var color = snapshot.IsFrozen ? FrozenCycleBoundaryColor : PlannedCycleBoundaryColor;
            var line = cache.Plot.Add.VerticalLine(snapshot.Position);
            line.Color = color;
            line.LinePattern = LinePattern.Dashed;
            line.LineWidth = snapshot.IsFrozen ? 1.8f : 1.2f;
            line.Text = $"#{snapshot.Sequence}";
            ApplyLineLabelStyle(line, Colors.White, color, 11f);
            cache.CycleBoundaryLines.Add(line);
            cache.CycleBoundaryStrokes.Add(UpsertVerticalStroke(
                cache.Plot,
                null,
                snapshot.Position,
                color,
                snapshot.IsFrozen ? 2.8f : 2.4f,
                LinePattern.Solid));
            cache.CycleBoundaries.Add(snapshot);
        }

        return true;
    }

    private static void AddCycleBoundaries(PlotCache cache, IReadOnlyList<CycleBoundarySnapshot> cycles)
    {
        cache.CycleBoundaries.Clear();
        cache.CycleBoundaryLines.Clear();
        cache.CycleBoundaryStrokes.Clear();
        foreach (var cycle in cycles)
        {
            var color = cycle.IsFrozen ? FrozenCycleBoundaryColor : PlannedCycleBoundaryColor;
            var line = cache.Plot.Add.VerticalLine(cycle.Position);
            line.Color = color;
            line.LinePattern = LinePattern.Dashed;
            line.LineWidth = cycle.IsFrozen ? 1.8f : 1.2f;
            line.Text = $"#{cycle.Sequence}";
            ApplyLineLabelStyle(line, Colors.White, color, 11f);
            cache.CycleBoundaries.Add(cycle);
            cache.CycleBoundaryLines.Add(line);
            cache.CycleBoundaryStrokes.Add(UpsertVerticalStroke(
                cache.Plot,
                null,
                cycle.Position,
                color,
                cycle.IsFrozen ? 2.8f : 2.4f,
                LinePattern.Solid));
        }
    }

    private void ApplyViewport(Plot plot)
    {
        if (_viewModel?.TimelineViewStartLocal is not DateTime start
            || _viewModel.TimelineViewEndLocal is not DateTime end
            || end <= start)
        {
            return;
        }

        plot.Axes.SetLimitsX(start.ToOADate(), end.ToOADate());
    }

    private static void SyncOverlayStrokes(PlotCache cache)
    {
        if (!cache.IsInitialized)
        {
            return;
        }

        if (cache.CurrentTimeStroke is not null)
        {
            var position = TryGetDouble(cache.CurrentTimeCursor, "Position")
                ?? TryGetDouble(cache.CurrentTimeCursor, "X");
            if (position is double currentX)
            {
                UpdateVerticalStrokeCoordinates(cache.Plot, cache.CurrentTimeStroke, currentX);
            }
        }

        for (var i = 0; i < cache.CycleBoundaryStrokes.Count && i < cache.CycleBoundaries.Count; i++)
        {
            UpdateVerticalStrokeCoordinates(cache.Plot, cache.CycleBoundaryStrokes[i], cache.CycleBoundaries[i].Position);
        }

    }

    private static void ApplyPlotStyle(Plot plot)
    {
        plot.FigureBackground.Color = Color.FromHex("#FBF7EF");
        plot.DataBackground.Color = Color.FromHex("#FFFDF8");
        plot.Axes.Color(AxisTextColor);
        plot.Legend.BackgroundColor = Color.FromHex("#FFF7EA");
        plot.Legend.OutlineColor = Color.FromHex("#D7D0C3");
        plot.Legend.FontColor = AxisTextColor;
        plot.Legend.FontName = ChineseFontName;
        plot.Legend.SetBestFontOnEachRender = false;

        ApplyChineseFont(plot.Axes.Bottom);
        ApplyChineseFont(plot.Axes.Left);
        foreach (var panel in plot.Axes.GetPanels())
        {
            ApplyChineseFont(panel);
        }
    }

    private static void SetLeftAxisTitle(Plot plot, string title)
    {
        plot.YLabel(title);
        ApplyAxisTitleStyle(plot.Axes.Left);
    }

    private static void ConfigureNumericAxis(
        Plot plot,
        IEnumerable<double> values,
        double minFloor,
        bool showAxis)
    {
        var data = values.Where(double.IsFinite).ToArray();
        var bottom = data.Length == 0 ? minFloor : data.Min();
        var top = data.Length == 0 ? minFloor + 1 : data.Max();

        if (top <= bottom)
        {
            top = bottom + 1;
        }

        var span = Math.Max(1d, top - bottom);
        var padding = span * 0.12;
        plot.Axes.SetLimitsY(Math.Min(minFloor, bottom - padding), top + padding);
        plot.Axes.Left.IsVisible = showAxis;
        ApplyUnifiedLeftAxisLayout(plot.Axes.Left);
        ApplyChineseFont(plot.Axes.Left);
    }

    private static void ConfigureDiscreteAxis(
        Plot plot,
        double min,
        double max,
        double[] ticks,
        string[] labels)
    {
        plot.Axes.Left.Min = min;
        plot.Axes.Left.Max = max;
        plot.Axes.Left.IsVisible = true;
        plot.Axes.Left.TickGenerator = new ScottPlot.TickGenerators.NumericManual(ticks, labels);
        ApplyUnifiedLeftAxisLayout(plot.Axes.Left);
        ForceAxisTickFont(plot.Axes.Left, labels);
        ApplyChineseFont(plot.Axes.Left);
    }

    private static void ApplyUnifiedLeftAxisLayout(object axis)
    {
        TrySetProperty(axis, "MinimumSize", UnifiedLeftAxisSize);
        TrySetProperty(axis, "Size", UnifiedLeftAxisSize);
    }

    private static IReadOnlyList<SeriesSnapshot> ExtractSnapshots(IReadOnlyList<ISeries>? seriesCollection)
    {
        if (seriesCollection is null || seriesCollection.Count == 0)
        {
            return [];
        }

        var result = new List<SeriesSnapshot>(seriesCollection.Count);
        foreach (var series in seriesCollection)
        {
            var snapshot = ExtractSnapshot(series);
            if (snapshot is not null)
            {
                result.Add(snapshot);
            }
        }

        return result;
    }

    private static SeriesSnapshot? ExtractSnapshot(ISeries series)
    {
        var valuesProperty = series.GetType().GetProperty("Values");
        if (valuesProperty?.GetValue(series) is not IEnumerable values)
        {
            return null;
        }

        var points = new List<Coordinates>();
        foreach (var item in values)
        {
            if (item is null)
            {
                continue;
            }

            var itemType = item.GetType();
            var rawDateTime = itemType.GetProperty("DateTime")?.GetValue(item);
            var rawValue = itemType.GetProperty("Value")?.GetValue(item);
            if (rawDateTime is not DateTime dateTime || rawValue is null)
            {
                continue;
            }

            try
            {
                points.Add(new Coordinates(dateTime.ToOADate(), Convert.ToDouble(rawValue)));
            }
            catch
            {
                continue;
            }
        }

        return points.Count == 0
            ? null
            : new SeriesSnapshot(series.Name ?? series.GetType().Name, points);
    }

    private static Color GetColor(string name)
    {
        return name switch
        {
            "需求曲线" => Color.FromHex("#D96C06"),
            "执行曲线" => Color.FromHex("#117A65"),
            "未来规划" => Color.FromHex("#3498DB"),
            "周期目标" => Color.FromHex("#8E44AD"),
            "舍内温度" => Color.FromHex("#C0392B"),
            "室外温度" => Color.FromHex("#2E86C1"),
            "湿度" => Color.FromHex("#16A085"),
            "负压" => Color.FromHex("#8E44AD"),
            "期望模式" => Color.FromHex("#F5A623"),
            "实际模式" => Color.FromHex("#E67E22"),
            "规划模式" => Color.FromHex("#3498DB"),
            "请求档位" => Color.FromHex("#8E44AD"),
            "执行档位" => Color.FromHex("#2471A3"),
            "规划档位" => Color.FromHex("#16A085"),
            "变频调频" => Color.FromHex("#7D3C98"),
            "定速风机开" => Color.FromHex("#1F7A5A"),
            "定速风机关" => Color.FromHex("#C0392B"),
            "风窗开大" => Color.FromHex("#2E86C1"),
            "风窗关小" => Color.FromHex("#D68910"),
            _ => Color.FromHex("#566573")
        };
    }

    private static void ApplyChineseFont(object? target)
    {
        if (target is null)
        {
            return;
        }

        var type = target.GetType();
        type.GetProperty("FontName")?.SetValue(target, ChineseFontName);
        ApplyChineseFont(type.GetProperty("Label")?.GetValue(target));
        ApplyChineseFont(type.GetProperty("LabelStyle")?.GetValue(target));
        ApplyChineseFont(type.GetProperty("TickLabelStyle")?.GetValue(target));
        type.GetMethod("SetBestFont", Type.EmptyTypes)?.Invoke(target, null);
    }

    private static void ApplyAxisTitleStyle(object axis)
    {
        ApplyChineseFont(axis);

        var axisType = axis.GetType();
        var label = axisType.GetProperty("Label")?.GetValue(axis);
        var labelStyle = axisType.GetProperty("LabelStyle")?.GetValue(axis);

        ApplyTextStyle(label, fontSize: 13f, color: AxisTextColor);
        ApplyTextStyle(labelStyle, fontSize: 13f, color: AxisTextColor);

        TrySetProperty(axis, "Margin", 8f);
        TrySetProperty(axis, "MinimumSize", 44f);
        TrySetProperty(axis, "Size", 44f);
        TrySetProperty(label, "OffsetX", -4f);
        TrySetProperty(label, "Padding", 0f);
        TrySetProperty(labelStyle, "OffsetX", -4f);
        TrySetProperty(labelStyle, "Padding", 0f);
    }

    private static void ApplyTextStyle(object? target, float fontSize, Color color)
    {
        if (target is null)
        {
            return;
        }

        ApplyChineseFont(target);
        TrySetProperty(target, "FontSize", fontSize);
        TrySetProperty(target, "TextSize", fontSize);
        TrySetProperty(target, "FontColor", color);
        TrySetProperty(target, "Color", color);
        TrySetProperty(target, "Bold", true);
    }

    private static void ApplyLineLabelStyle(object? line, Color fontColor, Color backgroundColor, float fontSize)
    {
        if (line is null)
        {
            return;
        }

        ApplyChineseFont(line);
        ApplyTextStyle(line, fontSize, fontColor);
        ApplyTextStyle(line.GetType().GetProperty("LabelStyle")?.GetValue(line), fontSize, fontColor);
        TrySetProperty(line, "LabelBackgroundColor", backgroundColor);
        TrySetProperty(line, "LabelFillColor", backgroundColor);
        TrySetProperty(line, "TextColor", fontColor);
        TrySetProperty(line, "FontColor", fontColor);
    }

    private static VerticalStrokeState UpsertVerticalStroke(
        Plot plot,
        VerticalStrokeState? existing,
        double x,
        Color color,
        float width,
        LinePattern pattern)
    {
        if (existing is null)
        {
            var points = CreateVerticalStrokeCoordinates(plot, x);
            var scatter = plot.Add.Scatter(points);
            ApplyStrokeStyle(scatter, color, width, pattern);
            return new VerticalStrokeState(points, scatter);
        }

        UpdateVerticalStrokeCoordinates(plot, existing, x);
        ApplyStrokeStyle(existing.Scatter, color, width, pattern);
        return existing;
    }

    private static void UpdateVerticalStrokeCoordinates(Plot plot, VerticalStrokeState stroke, double x)
    {
        var points = CreateVerticalStrokeCoordinates(plot, x);
        stroke.Points[0] = points[0];
        stroke.Points[1] = points[1];
    }

    private static List<Coordinates> CreateVerticalStrokeCoordinates(Plot plot, double x)
    {
        var yMin = plot.Axes.Left.Min;
        var yMax = plot.Axes.Left.Max;

        if (!double.IsFinite(yMin) || !double.IsFinite(yMax) || yMax <= yMin)
        {
            yMin = 0;
            yMax = 1;
        }

        return
        [
            new Coordinates(x, yMin),
            new Coordinates(x, yMax)
        ];
    }

    private static void ApplyStrokeStyle(dynamic scatter, Color color, float width, LinePattern pattern)
    {
        scatter.LegendText = string.Empty;
        scatter.Color = color;
        scatter.LineWidth = width;
        scatter.MarkerSize = 0;
        TrySetProperty(scatter, "LineColor", color);
        TrySetProperty(scatter, "LinePattern", pattern);
        var lineStyle = scatter.GetType().GetProperty("LineStyle")?.GetValue(scatter);
        TrySetProperty(lineStyle, "Color", color);
        TrySetProperty(lineStyle, "Width", width);
        TrySetProperty(lineStyle, "Pattern", pattern);
        TrySetProperty(lineStyle, "Hairline", false);
    }

    private static void ApplyVerticalLineStyle(object? line, Color color, float width, LinePattern pattern)
    {
        if (line is null)
        {
            return;
        }

        TrySetProperty(line, "Color", color);
        TrySetProperty(line, "LineColor", color);
        TrySetProperty(line, "LineWidth", width);
        TrySetProperty(line, "LinePattern", pattern);

        var lineStyle = line.GetType().GetProperty("LineStyle")?.GetValue(line);
        TrySetProperty(lineStyle, "Color", color);
        TrySetProperty(lineStyle, "Width", width);
        TrySetProperty(lineStyle, "Pattern", pattern);
        TrySetProperty(lineStyle, "Hairline", false);
    }

    private static double? TryGetDouble(object? target, string propertyName)
    {
        if (target is null)
        {
            return null;
        }

        var property = target.GetType().GetProperty(propertyName);
        if (property?.CanRead != true)
        {
            return null;
        }

        try
        {
            var value = property.GetValue(target);
            return value is null ? null : Convert.ToDouble(value);
        }
        catch
        {
            return null;
        }
    }

    private static void TrySetProperty(object? target, string propertyName, object value)
    {
        if (target is null)
        {
            return;
        }

        var property = target.GetType().GetProperty(propertyName);
        if (property is null || !property.CanWrite)
        {
            return;
        }

        try
        {
            property.SetValue(target, value);
        }
        catch
        {
        }
    }

    private static void ForceAxisTickFont(object axis, IEnumerable<string> labels)
    {
        ApplyChineseFont(axis);

        var tickLabelStyle = axis.GetType().GetProperty("TickLabelStyle")?.GetValue(axis);
        if (tickLabelStyle is null)
        {
            return;
        }

        var sampleText = string.Join(" ", labels);
        tickLabelStyle.GetType().GetProperty("FontName")?.SetValue(tickLabelStyle, ChineseFontName);
        tickLabelStyle.GetType().GetProperty("Text")?.SetValue(tickLabelStyle, sampleText);
        tickLabelStyle.GetType().GetMethod("SetBestFont", Type.EmptyTypes)?.Invoke(tickLabelStyle, null);
    }

    private void TimelinePointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (sender is not Control control || _viewModel is null)
        {
            return;
        }

        var width = Math.Max(control.Bounds.Width, 1);
        var anchorRatio = e.GetPosition(control).X / width;
        _viewModel.ZoomAt(anchorRatio, e.Delta.Y > 0 ? 0.8 : 1.25);
        RefreshViewportOnly();
        e.Handled = true;
    }

    private void TimelinePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control || !e.GetCurrentPoint(control).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _isPanning = true;
        _lastPointerPosition = e.GetPosition(control);
        e.Pointer.Capture(control);
        e.Handled = true;
    }

    private void TimelinePointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isPanning || sender is not Control control || _viewModel is null)
        {
            return;
        }

        var nowUtc = DateTime.UtcNow;
        if (nowUtc - _lastPanAppliedAtUtc < PanThrottle)
        {
            return;
        }

        var position = e.GetPosition(control);
        var deltaX = position.X - _lastPointerPosition.X;
        _lastPointerPosition = position;

        var width = Math.Max(control.Bounds.Width, 1);
        _viewModel.Pan(-deltaX / width);
        RefreshViewportOnly();
        _lastPanAppliedAtUtc = nowUtc;
        e.Handled = true;
    }

    private void TimelinePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isPanning)
        {
            return;
        }

        _isPanning = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private sealed record SeriesSnapshot(string Name, List<Coordinates> Points);

    private sealed record CycleBoundarySnapshot(int Sequence, double Position, bool IsFrozen)
    {
        public bool Matches(CycleBoundarySnapshot other) =>
            Sequence == other.Sequence && Position.Equals(other.Position) && IsFrozen == other.IsFrozen;
    }

    private sealed record SeriesState(string Name, List<Coordinates> Points, dynamic Scatter);

    private sealed record VerticalStrokeState(List<Coordinates> Points, dynamic Scatter);

    private sealed class PlotCache
    {
        public bool IsInitialized { get; set; }
        public Plot Plot { get; set; } = null!;
        public Dictionary<string, SeriesState> Series { get; } = new(StringComparer.Ordinal);
        public List<CycleBoundarySnapshot> CycleBoundaries { get; } = [];
        public List<dynamic> CycleBoundaryLines { get; } = [];
        public List<VerticalStrokeState> CycleBoundaryStrokes { get; } = [];
        public dynamic? CurrentTimeCursor { get; set; }
        public VerticalStrokeState? CurrentTimeStroke { get; set; }

        public void Reset()
        {
            IsInitialized = false;
            Plot = null!;
            ResetRuntime();
        }

        public void ResetRuntime()
        {
            Series.Clear();
            CycleBoundaries.Clear();
            CycleBoundaryLines.Clear();
            CycleBoundaryStrokes.Clear();
            CurrentTimeCursor = null;
            CurrentTimeStroke = null;
        }
    }
}
