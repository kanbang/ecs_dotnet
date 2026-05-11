using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Awing.EnvironmentControl.App.ViewModels;

namespace Awing.EnvironmentControl.App.Views;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _simulationTimer;
    private readonly DispatcherTimer _instructionTimer;
    private DateTimeOffset _lastSimulationTickUtc;
    private SimulationTimelineWindow? _timelineWindow;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = MainWindowViewModel.CreateDefault();
        _simulationTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _simulationTimer.Tick += SimulationTimer_Tick;

        _instructionTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(20)
        };
        _instructionTimer.Tick += InstructionTimer_Tick;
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

    private void StartSimulation_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        vm.SimulationWorkbench.Start();
        _lastSimulationTickUtc = DateTimeOffset.UtcNow;
        _simulationTimer.Start();
        _instructionTimer.Start();
    }

    private void PauseSimulation_Click(object? sender, RoutedEventArgs e)
    {
        _simulationTimer.Stop();
        _instructionTimer.Stop();

        if (DataContext is MainWindowViewModel vm)
        {
            vm.SimulationWorkbench.Pause();
        }
    }

    private void ResetSimulation_Click(object? sender, RoutedEventArgs e)
    {
        _simulationTimer.Stop();
        _instructionTimer.Stop();

        if (DataContext is MainWindowViewModel vm)
        {
            vm.SimulationWorkbench.Reset();
        }
    }

    private void StepSimulation_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.SimulationWorkbench.StepOnce();
        }
    }

    private void ApplySimulationInput_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.SimulationWorkbench.ApplyInput();
        }
    }

    private void ApplySimulationQuickScenario_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || sender is not Button button || button.Tag is not string key)
        {
            return;
        }

        vm.SimulationWorkbench.ApplyQuickScenario(key);
    }

    private void ApplySimulationSignalPreset_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || sender is not Button button || button.Tag is not string key)
        {
            return;
        }

        vm.SimulationWorkbench.ApplySignalPreset(key);
    }

    private void ApplySimulationAieccsPreset_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || sender is not Button button || button.Tag is not string key)
        {
            return;
        }

        vm.SimulationWorkbench.ApplyAieccsPreset(key);
    }

    private void CaptureSimulationAieccsParameters_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.SimulationWorkbench.CaptureCurrentAieccsParameters();
        }
    }

    private void ApplySelectedSimulationAieccsParameters_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.SimulationWorkbench.ApplySelectedAieccsParameters();
        }
    }

    private void ResetReplaySimulationAieccsParameters_Click(object? sender, RoutedEventArgs e)
    {
        _simulationTimer.Stop();
        _instructionTimer.Stop();

        if (DataContext is MainWindowViewModel vm)
        {
            vm.SimulationWorkbench.ResetAndReplaySelectedAieccsParameters();
        }
    }

    private void AddSimulationSignalEvent_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.SimulationWorkbench.AddSignalEvent();
        }
    }

    private void RemoveSimulationSignalEvent_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || sender is not Button button)
        {
            return;
        }

        if (button.Tag is Guid id)
        {
            vm.SimulationWorkbench.RemoveSignalEvent(id);
            return;
        }

        if (button.Tag is string raw && Guid.TryParse(raw, out var parsed))
        {
            vm.SimulationWorkbench.RemoveSignalEvent(parsed);
        }
    }

    private async void CopyCurrentState_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
        {
            return;
        }

        var text = vm.SimulationWorkbench.BuildCurrentStateClipboardText();
        await clipboard.SetTextAsync(text);
    }

    private void TimelineZoomIn_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.SimulationWorkbench.ZoomIn();
        }
    }

    private void TimelineZoomOut_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.SimulationWorkbench.ZoomOut();
        }
    }

    private void TimelineCenterOnCurrent_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.SimulationWorkbench.CenterOnCurrent();
        }
    }

    private void OpenTimelineFullscreen_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        if (_timelineWindow is { IsVisible: true })
        {
            _timelineWindow.Activate();
            return;
        }

        _timelineWindow = new SimulationTimelineWindow(vm.SimulationWorkbench);
        _timelineWindow.Closed += (_, _) => _timelineWindow = null;
        _timelineWindow.Show();
    }

    private void SimulationTimer_Tick(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var elapsed = _lastSimulationTickUtc == default
            ? _simulationTimer.Interval
            : now - _lastSimulationTickUtc;
        _lastSimulationTickUtc = now;
        vm.SimulationWorkbench.Advance(elapsed);
    }

    private void InstructionTimer_Tick(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        vm.SimulationWorkbench.AdvanceInstructionDisplay(DateTimeOffset.UtcNow);
    }
}
