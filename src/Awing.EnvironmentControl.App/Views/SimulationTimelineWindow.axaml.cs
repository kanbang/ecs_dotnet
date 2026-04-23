using Avalonia.Controls;
using Awing.EnvironmentControl.App.ViewModels;

namespace Awing.EnvironmentControl.App.Views;

public partial class SimulationTimelineWindow : Window
{
    public SimulationTimelineWindow()
    {
        InitializeComponent();
        WindowState = WindowState.Maximized;
    }

    public SimulationTimelineWindow(SimulationWorkbenchViewModel viewModel)
        : this()
    {
        DataContext = viewModel;
    }
}
