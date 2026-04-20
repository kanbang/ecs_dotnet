using Avalonia.Controls;
using Avalonia.Interactivity;
using Awing.EnvironmentControl.App.ViewModels;

namespace Awing.EnvironmentControl.App.Views;

public partial class SimulationTimelineWindow : Window
{
    public SimulationTimelineWindow(SimulationWorkbenchViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        WindowState = WindowState.Maximized;
    }

    private SimulationWorkbenchViewModel? ViewModel => DataContext as SimulationWorkbenchViewModel;

    private void TimelineZoomIn_Click(object? sender, RoutedEventArgs e) => ViewModel?.ZoomIn();

    private void TimelineZoomOut_Click(object? sender, RoutedEventArgs e) => ViewModel?.ZoomOut();

    private void TimelineCenterOnCurrent_Click(object? sender, RoutedEventArgs e) => ViewModel?.CenterOnCurrent();

    private void CloseWindow_Click(object? sender, RoutedEventArgs e) => Close();
}
