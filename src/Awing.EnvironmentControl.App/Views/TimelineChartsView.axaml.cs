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

    private readonly List<AvaPlot> _plots = [];
    private SimulationWorkbenchViewModel? _viewModel;
    private bool _isPanning;
    private Point _lastPointerPosition;
    private DateTime _lastPanAppliedAtUtc;

    public TimelineChartsView()
    {
        InitializeComponent();

        _plots.Add(AirVolumePlot);
        _plots.Add(ModePlot);
        _plots.Add(LevelPlot);
        _plots.Add(ActionPlot);

        foreach (var plot in _plots)
        {
            plot.UserInputProcessor.Disable();
        }

        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) => RenderAllPlots();
        DetachedFromVisualTree += (_, _) => Unsubscribe();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        Unsubscribe();

        _viewModel = DataContext as SimulationWorkbenchViewModel;
        if (_viewModel is null)
        {
            RenderAllPlots();
            return;
        }

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.SummaryRows.CollectionChanged += OnCollectionChanged;

        RenderAllPlots();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (ReferenceEquals(sender, _viewModel?.SummaryRows))
        {
            RenderAllPlots();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SimulationWorkbenchViewModel.AirVolumeSeries)
            or nameof(SimulationWorkbenchViewModel.ModeSeries)
            or nameof(SimulationWorkbenchViewModel.LevelSeries)
            or nameof(SimulationWorkbenchViewModel.ActionSeries)
            or nameof(SimulationWorkbenchViewModel.TimelineZoom)
            or nameof(SimulationWorkbenchViewModel.TimelineViewStartLocal)
            or nameof(SimulationWorkbenchViewModel.TimelineViewEndLocal))
        {
            RenderAllPlots();
        }
    }

    private void Unsubscribe()
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.SummaryRows.CollectionChanged -= OnCollectionChanged;
        _viewModel = null;
    }

    private void RenderAllPlots()
    {
        RenderAirVolumePlot();
        RenderModePlot();
        RenderLevelPlot();
        RenderActionPlot();
    }

    private void TimelinePointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (sender is not Control control || _viewModel is null)
        {
            return;
        }

        var width = Math.Max(control.Bounds.Width, 1);
        var anchorRatio = e.GetPosition(control).X / width;
        var factor = e.Delta.Y > 0 ? 0.8 : 1.25;

        _viewModel.ZoomAt(anchorRatio, factor);
        RenderAllPlots();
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
        RenderAllPlots();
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

    private void RenderAirVolumePlot()
    {
        ConfigureSeriesPlot(
            AirVolumePlot,
            "风量",
            _viewModel?.AirVolumeSeries,
            CreateLineSeries,
            plot => plot.Axes.Left.Min = 0);
    }

    private void RenderModePlot()
    {
        ConfigureSeriesPlot(
            ModePlot,
            "模式",
            _viewModel?.ModeSeries,
            CreateLineSeries,
            plot =>
            {
                plot.Axes.Left.Min = 0.5;
                plot.Axes.Left.Max = 3.5;
                plot.Axes.Left.TickGenerator = new ScottPlot.TickGenerators.NumericManual(
                    [1, 2, 3],
                    ["最小", "过渡", "纵向"]);
            });
    }

    private void RenderLevelPlot()
    {
        ConfigureSeriesPlot(
            LevelPlot,
            "档位",
            _viewModel?.LevelSeries,
            CreateLineSeries,
            plot => plot.Axes.Left.Min = 0);
    }

    private void RenderActionPlot()
    {
        ConfigureSeriesPlot(
            ActionPlot,
            "动作",
            _viewModel?.ActionSeries,
            CreateMarkerSeries,
            plot =>
            {
                plot.Axes.Left.Min = 0.5;
                plot.Axes.Left.Max = 5.5;
                plot.Axes.Left.TickGenerator = new ScottPlot.TickGenerators.NumericManual(
                    [1, 2, 3, 4, 5],
                    ["变频", "定速开", "定速关", "风窗开大", "风窗关小"]);
            });
    }

    private void ConfigureSeriesPlot(
        AvaPlot plotControl,
        string title,
        IReadOnlyList<ISeries>? sourceSeries,
        Func<Plot, SeriesSnapshot, IPlottable?> createSeries,
        Action<Plot> configureYAxis)
    {
        var plot = plotControl.Plot;

        plot.Clear();
        plot.Title(title);
        plot.XLabel("时间");
        plot.Axes.DateTimeTicksBottom();
        plot.HideGrid();
        plot.ShowLegend(Alignment.UpperRight);

        ApplyPlotStyle(plot);
        foreach (var snapshot in ExtractSnapshots(sourceSeries))
        {
            createSeries(plot, snapshot);
        }

        plot.Axes.AutoScale();
        configureYAxis(plot);
        AddCurrentTimeCursor(plot);

        if (TryApplyViewModelViewport(plot))
        {
            plotControl.Refresh();
            return;
        }

        plotControl.Refresh();
    }

    private void AddCurrentTimeCursor(Plot plot)
    {
        if (_viewModel is null)
        {
            return;
        }

        var currentTimeText = _viewModel.SummaryRows.FirstOrDefault(x => x.Name == "当前时间")?.Value
            ?? _viewModel.SummaryRows.FirstOrDefault(x => x.Name == "褰撳墠鏃堕棿")?.Value;

        if (!DateTime.TryParse(currentTimeText, out var currentTime))
        {
            return;
        }

        var cursor = plot.Add.VerticalLine(currentTime.ToOADate());
        cursor.Color = Colors.DarkRed;
        cursor.LineWidth = 2;
        cursor.Text = $"当前 {currentTime:HH:mm:ss}";
    }

    private bool TryApplyViewModelViewport(Plot plot)
    {
        if (_viewModel?.TimelineViewStartLocal is not DateTime start
            || _viewModel.TimelineViewEndLocal is not DateTime end
            || end <= start)
        {
            return false;
        }

        var limits = plot.Axes.GetLimits();
        plot.Axes.SetLimits(new AxisLimits(
            start.ToOADate(),
            end.ToOADate(),
            limits.Bottom,
            limits.Top));

        return true;
    }

    private static void ApplyPlotStyle(Plot plot)
    {
        plot.FigureBackground.Color = Color.FromHex("#FBF7EF");
        plot.DataBackground.Color = Color.FromHex("#FFFDF8");
        plot.Axes.Color(Color.FromHex("#5F5142"));
        plot.Legend.BackgroundColor = Color.FromHex("#FFF7EA");
        plot.Legend.OutlineColor = Color.FromHex("#D7D0C3");
        plot.Legend.FontColor = Color.FromHex("#5F5142");
        plot.Legend.FontName = ChineseFontName;
        plot.Legend.SetBestFontOnEachRender = false;

        ApplyChineseFont(plot.Axes.Bottom);
        ApplyChineseFont(plot.Axes.Left);
        foreach (var panel in plot.Axes.GetPanels())
        {
            ApplyChineseFont(panel);
        }
    }

    private static IPlottable? CreateLineSeries(Plot plot, SeriesSnapshot snapshot)
    {
        if (snapshot.Xs.Length == 0)
        {
            return null;
        }

        var scatter = plot.Add.Scatter(snapshot.Xs, snapshot.Ys);
        scatter.LegendText = snapshot.Name;
        scatter.LineWidth = 2.5f;
        scatter.MarkerSize = 0;
        scatter.Color = GetColor(snapshot.Name);
        return scatter;
    }

    private static IPlottable? CreateMarkerSeries(Plot plot, SeriesSnapshot snapshot)
    {
        if (snapshot.Xs.Length == 0)
        {
            return null;
        }

        var scatter = plot.Add.Scatter(snapshot.Xs, snapshot.Ys);
        scatter.LegendText = snapshot.Name;
        scatter.LineWidth = 0;
        scatter.MarkerSize = 8;
        scatter.Color = GetColor(snapshot.Name);
        return scatter;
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

        var xs = new List<double>();
        var ys = new List<double>();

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
                xs.Add(dateTime.ToOADate());
                ys.Add(Convert.ToDouble(rawValue));
            }
            catch
            {
                continue;
            }
        }

        return xs.Count == 0
            ? null
            : new SeriesSnapshot(NormalizeSeriesName(series.Name ?? series.GetType().Name), xs.ToArray(), ys.ToArray());
    }

    private static Color GetColor(string name)
    {
        return NormalizeSeriesName(name) switch
        {
            "需求曲线" => Color.FromHex("#D96C06"),
            "执行曲线" => Color.FromHex("#117A65"),
            "未来规划" => Color.FromHex("#3498DB"),
            "周期目标" => Color.FromHex("#8E44AD"),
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

    private static string NormalizeSeriesName(string name)
    {
        return name switch
        {
            "闇€姹傛洸绾?" => "需求曲线",
            "鎵ц鏇茬嚎" => "执行曲线",
            "鏈潵瑙勫垝" => "未来规划",
            "鍛ㄦ湡鐩爣" => "周期目标",
            "鏈熸湜妯″紡" => "期望模式",
            "瀹為檯妯″紡" => "实际模式",
            "瑙勫垝妯″紡" => "规划模式",
            "璇锋眰妗ｄ綅" => "请求档位",
            "鎵ц妗ｄ綅" => "执行档位",
            "瑙勫垝妗ｄ綅" => "规划档位",
            "鍙橀璋冮" => "变频调频",
            "瀹氶€熼鏈哄紑" => "定速风机开",
            "瀹氶€熼鏈哄叧" => "定速风机关",
            "椋庣獥寮€澶?" => "风窗开大",
            "椋庣獥鍏冲皬" => "风窗关小",
            _ => name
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

    private sealed record SeriesSnapshot(string Name, double[] Xs, double[] Ys);
}
