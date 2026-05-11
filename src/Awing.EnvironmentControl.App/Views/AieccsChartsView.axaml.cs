using System.ComponentModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Awing.EnvironmentControl.App.ViewModels;
using ScottPlot;
using ScottPlot.Avalonia;

namespace Awing.EnvironmentControl.App.Views;

public partial class AieccsChartsView : UserControl
{
    private readonly AvaPlot[] _plots;
    private readonly HashSet<AvaPlot> _initializedPlots = [];
    private SimulationWorkbenchViewModel? _viewModel;
    private int _activeInteractions;
    private bool _renderPending;

    public AieccsChartsView()
    {
        InitializeComponent();

        _plots =
        [
            PerceivedTemperaturePlot,
            TargetAirflowPlot,
            CoolingDemandPlot,
            WetPadEfficiencyPlot
        ];

        foreach (var plot in _plots)
        {
            plot.PointerPressed += Plot_PointerPressed;
            plot.PointerReleased += Plot_PointerReleased;
            plot.PointerCaptureLost += Plot_PointerCaptureLost;
        }

        DataContextChanged += (_, _) => AttachToViewModel();
        AttachedToVisualTree += (_, _) => AttachToViewModel();
        DetachedFromVisualTree += (_, _) => DetachFromViewModel();
    }

    private void AttachToViewModel()
    {
        var next = DataContext as SimulationWorkbenchViewModel;
        if (ReferenceEquals(_viewModel, next))
        {
            RequestRenderAll();
            return;
        }

        DetachFromViewModel();
        _viewModel = next;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        RequestRenderAll();
    }

    private void DetachFromViewModel()
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null)
        {
            return;
        }

        if (e.PropertyName is nameof(SimulationWorkbenchViewModel.AieccsPerceivedTemperaturePoints)
            or nameof(SimulationWorkbenchViewModel.AieccsTargetAirflowPoints)
            or nameof(SimulationWorkbenchViewModel.AieccsCoolingDemandPoints)
            or nameof(SimulationWorkbenchViewModel.AieccsWetPadEfficiencyPoints))
        {
            RequestRenderAll();
        }
    }

    private void Plot_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _activeInteractions++;
    }

    private void Plot_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        CompleteInteraction();
    }

    private void Plot_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        CompleteInteraction();
    }

    private void CompleteInteraction()
    {
        _activeInteractions = Math.Max(0, _activeInteractions - 1);
        if (_activeInteractions == 0 && _renderPending)
        {
            RenderAll();
        }
    }

    private void RequestRenderAll()
    {
        if (_activeInteractions > 0)
        {
            _renderPending = true;
            return;
        }

        RenderAll();
    }

    private void RenderAll()
    {
        _renderPending = false;

        if (_viewModel is null)
        {
            RenderPlot(PerceivedTemperaturePlot, "AIECCS 体感温度", Array.Empty<SimulationTimelinePoint>(), "#C97A1A", "°C");
            RenderPlot(TargetAirflowPlot, "AIECCS 目标风量", Array.Empty<SimulationTimelinePoint>(), "#1F7A5A", "m3/h");
            RenderPlot(CoolingDemandPlot, "AIECCS 冷却需求", Array.Empty<SimulationTimelinePoint>(), "#2B6CA3", "kW");
            RenderPlot(WetPadEfficiencyPlot, "AIECCS 湿帘效率", Array.Empty<SimulationTimelinePoint>(), "#7A3E9D", "-");
            return;
        }

        RenderPlot(PerceivedTemperaturePlot, "AIECCS 体感温度", _viewModel.AieccsPerceivedTemperaturePoints, "#C97A1A", "°C");
        RenderPlot(TargetAirflowPlot, "AIECCS 目标风量", _viewModel.AieccsTargetAirflowPoints, "#1F7A5A", "m3/h");
        RenderPlot(CoolingDemandPlot, "AIECCS 冷却需求", _viewModel.AieccsCoolingDemandPoints, "#2B6CA3", "kW");
        RenderPlot(WetPadEfficiencyPlot, "AIECCS 湿帘效率", _viewModel.AieccsWetPadEfficiencyPoints, "#7A3E9D", "-");
    }

    private void RenderPlot(AvaPlot host, string title, IReadOnlyList<SimulationTimelinePoint> points, string colorHex, string unit)
    {
        var plot = host.Plot;

        if (_initializedPlots.Add(host))
        {
            plot.Axes.DateTimeTicksBottom();
            plot.Axes.Bottom.Label.Text = string.Empty;
            ScottPlotFontHelper.ApplyPlotChineseText(plot);
            plot.Axes.Title.Label.ForeColor = Color.FromHex("#2F2419");
            plot.Axes.Left.Label.ForeColor = Color.FromHex("#5F5142");
            plot.Axes.Left.TickLabelStyle.ForeColor = Color.FromHex("#5F5142");
            plot.Axes.Bottom.TickLabelStyle.ForeColor = Color.FromHex("#5F5142");
            plot.Axes.Bottom.MajorTickStyle.Color = Color.FromHex("#D7D0C3");
            plot.Axes.Left.MajorTickStyle.Color = Color.FromHex("#D7D0C3");
            plot.Axes.FrameColor(Color.FromHex("#D7D0C3"));
            plot.FigureBackground.Color = Color.FromHex("#FBF7EF");
            plot.DataBackground.Color = Color.FromHex("#FFFDF8");
        }

        plot.Clear();
        plot.Title(title);
        plot.Axes.Left.Label.Text = unit;
        ScottPlotFontHelper.ApplyPlotChineseText(plot);

        if (points.Count > 0)
        {
            var xs = points.Select(item => item.Time.ToOADate()).ToArray();
            var ys = points.Select(item => item.Value).ToArray();
            var line = plot.Add.Scatter(xs, ys);
            line.Color = Color.FromHex(colorHex);
            line.LineWidth = 2.2f;
            line.MarkerSize = 0;
            plot.Axes.AutoScale();
        }

        host.Refresh();
    }
}
