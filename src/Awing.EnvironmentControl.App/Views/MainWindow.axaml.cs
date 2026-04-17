using Avalonia.Controls;
using Avalonia.Interactivity;
using Awing.EnvironmentControl.App.ViewModels;

namespace Awing.EnvironmentControl.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = MainWindowViewModel.CreateDefault();
    }

    private void RefreshScenario_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.RefreshComputation();
        }
    }

    private void ResetScenario_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.ResetScenario();
        }
    }

    private void SaveFeedback_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.SaveFeedback();
        }
    }

    private void RefreshVentilationCurveTest_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.RefreshVentilationCurveTest();
        }
    }

    private void RefreshRespiratoryCurveTest_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.RefreshRespiratoryCurveTest();
        }
    }

    private void RefreshTemperatureCurveTest_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.RefreshTemperatureCurveTest();
        }
    }

    private void RefreshWeatherCurveTest_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.RefreshWeatherCurveTest();
        }
    }

    private void RefreshWeightCurveTest_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.RefreshWeightCurveTest();
        }
    }
}
