using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Awing.EnvironmentControl.App.ViewModels;

namespace Awing.EnvironmentControl.App.Views;

public partial class SimulationTimelinePanel : UserControl
{
    public static readonly StyledProperty<string> PanelTitleProperty =
        AvaloniaProperty.Register<SimulationTimelinePanel, string>(nameof(PanelTitle), "时序图表");

    public static readonly StyledProperty<bool> ShowFullscreenButtonProperty =
        AvaloniaProperty.Register<SimulationTimelinePanel, bool>(nameof(ShowFullscreenButton));

    public static readonly StyledProperty<bool> ShowCloseButtonProperty =
        AvaloniaProperty.Register<SimulationTimelinePanel, bool>(nameof(ShowCloseButton));

    public event EventHandler<RoutedEventArgs>? FullscreenRequested;

    public SimulationTimelinePanel()
    {
        InitializeComponent();
    }

    public string PanelTitle
    {
        get => GetValue(PanelTitleProperty);
        set => SetValue(PanelTitleProperty, value);
    }

    public bool ShowFullscreenButton
    {
        get => GetValue(ShowFullscreenButtonProperty);
        set => SetValue(ShowFullscreenButtonProperty, value);
    }

    public bool ShowCloseButton
    {
        get => GetValue(ShowCloseButtonProperty);
        set => SetValue(ShowCloseButtonProperty, value);
    }

    private SimulationWorkbenchViewModel? ViewModel => DataContext as SimulationWorkbenchViewModel;

    private void TimelineZoomIn_Click(object? sender, RoutedEventArgs e) => ViewModel?.ZoomIn();

    private void TimelineZoomOut_Click(object? sender, RoutedEventArgs e) => ViewModel?.ZoomOut();

    private void TimelineCenterOnCurrent_Click(object? sender, RoutedEventArgs e) => ViewModel?.CenterOnCurrent();

    private void OpenFullscreen_Click(object? sender, RoutedEventArgs e) =>
        FullscreenRequested?.Invoke(this, e);

    private void CloseHostWindow_Click(object? sender, RoutedEventArgs e)
    {
        if (VisualRoot is Window window)
        {
            window.Close();
        }
    }
}
