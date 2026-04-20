using Avalonia.Controls;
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
}
