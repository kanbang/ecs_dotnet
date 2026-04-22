using System.Collections.ObjectModel;
using System.Globalization;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Validation.Models;
using Awing.EnvironmentControl.Validation.Services;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.Kernel;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace Awing.EnvironmentControl.App.ViewModels;

public sealed class SimulationWorkbenchViewModel : ViewModelBase
{
    private readonly EnvironmentControlConfiguration _configuration;
    private readonly EnvironmentSimulationEngine _engine;
    private readonly DateTimeAxis _sharedTimeAxis;
    private readonly Axis _airVolumeAxis;
    private readonly Axis _modeAxis;
    private readonly Axis _levelAxis;
    private readonly Axis _actionAxis;
    private readonly IReadOnlyList<string> _fixedFanCatalog;
    private readonly IReadOnlyList<string> _variableFanCatalog;

    private EnvironmentSimulationSession _session;
    private double _playbackSpeed;
    private int _simulationStepSeconds;
    private int _planningCycleCount;
    private double _timelineZoom;
    private bool _autoScrollEnabled;
    private double _carryOverSteps;
    private DateTimeOffset? _executionClockTime;
    private DateTimeOffset? _executionAnchorUtc;
    private DateTimeOffset? _executionAnchorTime;
    private SimulationInstructionEquipmentFilter _selectedInstructionEquipment = SimulationInstructionEquipmentFilter.CreateAll();
    private string _sessionSummary = string.Empty;
    private string _viewportSummary = string.Empty;
    private string _timelineRangeLabel = string.Empty;
    private string _environmentSnapshotSummary = string.Empty;
    private string _driftStatusSummary = string.Empty;
    private string _sampleSelectionSummary = "还没有采样点，先单步推进或启动模拟。";
    private string _selectedSampleReason = "生成采样点后，这里会显示当前样本的控制原因。";
    private string _selectedSampleAdjustmentSummary = "当前样本没有周期内调整。";
    private string _selectedCycleVisualSummary = "选中采样点后，这里会显示当前周期的时序快照。";
    private string _selectedCycleKeyFacts = string.Empty;
    private SimulationCycleBandViewModel? _selectedCycleBand;
    private DateTimeOffset? _lastCenteredTime;
    private long? _timelineDataMinTicks;
    private long? _timelineDataMaxTicks;
    private IReadOnlyList<string> _timelineTickLabels = ["", "", "", "", "", "", ""];
    private SimulationSampleRowViewModel? _selectedSample;

    private IReadOnlyList<ISeries> _airVolumeSeries = Array.Empty<ISeries>();
    private IReadOnlyList<ISeries> _environmentSeries = Array.Empty<ISeries>();
    private IReadOnlyList<ISeries> _modeSeries = Array.Empty<ISeries>();
    private IReadOnlyList<ISeries> _levelSeries = Array.Empty<ISeries>();
    private IReadOnlyList<ISeries> _actionSeries = Array.Empty<ISeries>();
    private IReadOnlyList<Axis> _timeAxes = Array.Empty<Axis>();
    private IReadOnlyList<Axis> _airVolumeYAxes = Array.Empty<Axis>();
    private IReadOnlyList<Axis> _modeYAxes = Array.Empty<Axis>();
    private IReadOnlyList<Axis> _levelYAxes = Array.Empty<Axis>();
    private IReadOnlyList<Axis> _actionYAxes = Array.Empty<Axis>();
    private IReadOnlyList<RectangularSection> _airVolumeSections = Array.Empty<RectangularSection>();
    private IReadOnlyList<RectangularSection> _modeSections = Array.Empty<RectangularSection>();
    private IReadOnlyList<RectangularSection> _levelSections = Array.Empty<RectangularSection>();
    private IReadOnlyList<RectangularSection> _actionSections = Array.Empty<RectangularSection>();
    private IReadOnlyList<SimulationTimelinePoint> _airVolumeDemandPoints = Array.Empty<SimulationTimelinePoint>();
    private IReadOnlyList<SimulationTimelinePoint> _airVolumeExecutedPoints = Array.Empty<SimulationTimelinePoint>();
    private IReadOnlyList<SimulationTimelinePoint> _airVolumePlannedPoints = Array.Empty<SimulationTimelinePoint>();
    private IReadOnlyList<SimulationCycleBoundaryViewModel> _timelineCycleBoundaries = Array.Empty<SimulationCycleBoundaryViewModel>();
    private string _activeQuickScenarioTitle = "默认稳态";
    private string _activeSignalPresetTitle = "稳定";

    private readonly Dictionary<string, int> _levelCodeMap = new(StringComparer.OrdinalIgnoreCase);

    public SimulationWorkbenchViewModel(EnvironmentControlConfiguration configuration)
    {
        _configuration = configuration;
        _engine = new EnvironmentSimulationEngine();
        SimulationInput = ScenarioInputViewModel.FromScenario(EnvironmentControlScenarioFactory.CreateDefault(configuration));
        ApplyDefaultTestOverrides();
        SignalInput = new SimulationSignalInputViewModel();
        _playbackSpeed = 20;
        _simulationStepSeconds = 5;
        _planningCycleCount = 3;
        _timelineZoom = 4;
        _autoScrollEnabled = true;

        _sharedTimeAxis = new DateTimeAxis(TimeSpan.FromMinutes(1), value =>
            value.ToString("HH:mm:ss", CultureInfo.InvariantCulture))
        {
            LabelsPaint = new SolidColorPaint(new SKColor(0x5D, 0x6D, 0x7E)),
            TextSize = 11,
            SeparatorsPaint = new SolidColorPaint(new SKColor(0xDE, 0xD7, 0xCB)) { StrokeThickness = 1 },
            ForceStepToMin = true,
            MinStep = TimeSpan.FromSeconds(10).Ticks,
            AnimationsSpeed = TimeSpan.Zero
        };

        _airVolumeAxis = new Axis
        {
            Name = "风量",
            NamePaint = null,
            NameTextSize = 0,
            LabelsPaint = null,
            TextSize = 0,
            MinLimit = 0,
            SeparatorsPaint = new SolidColorPaint(new SKColor(0xEA, 0xE2, 0xD4)) { StrokeThickness = 1 },
            AnimationsSpeed = TimeSpan.Zero
        };

        _modeAxis = new Axis
        {
            Name = "模式",
            NamePaint = null,
            NameTextSize = 0,
            LabelsPaint = null,
            TextSize = 0,
            MinStep = 1,
            MinLimit = 0.5,
            MaxLimit = 3.5,
            Labeler = _ => string.Empty,
            SeparatorsPaint = new SolidColorPaint(new SKColor(0xEA, 0xE2, 0xD4)) { StrokeThickness = 1 },
            AnimationsSpeed = TimeSpan.Zero
        };

        _levelAxis = new Axis
        {
            Name = "档位",
            NamePaint = null,
            NameTextSize = 0,
            LabelsPaint = null,
            TextSize = 0,
            MinStep = 1,
            MinLimit = 0,
            Labeler = _ => string.Empty,
            SeparatorsPaint = new SolidColorPaint(new SKColor(0xEA, 0xE2, 0xD4)) { StrokeThickness = 1 },
            AnimationsSpeed = TimeSpan.Zero
        };

        _actionAxis = new Axis
        {
            Name = "动作",
            NamePaint = null,
            NameTextSize = 0,
            LabelsPaint = null,
            TextSize = 0,
            MinStep = 1,
            MinLimit = 0.5,
            MaxLimit = 5.5,
            Labeler = _ => string.Empty,
            SeparatorsPaint = new SolidColorPaint(new SKColor(0xEA, 0xE2, 0xD4)) { StrokeThickness = 1 },
            AnimationsSpeed = TimeSpan.Zero
        };

        _timeAxes = [_sharedTimeAxis];
        _airVolumeYAxes = [_airVolumeAxis];
        _modeYAxes = [_modeAxis];
        _levelYAxes = [_levelAxis];
        _actionYAxes = [_actionAxis];
        _fixedFanCatalog = configuration.FanUnitSettings
            .Select(item => item.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _variableFanCatalog = configuration.Ventilation.TransitionalLevels
            .SelectMany(level => level.VariableFanUnitList)
            .Concat(configuration.Ventilation.LongitudinalLevels.SelectMany(level => level.VariableFanUnitList))
            .Select(fan => fan.Name ?? fan.ModelName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _session = CreateSession(SimulationInput.ToScenario(), SignalInput.ToSignalProfile());
        RebuildProjection(resetViewport: true);
    }

    public ScenarioInputViewModel SimulationInput { get; }

    public SimulationSignalInputViewModel SignalInput { get; }

    public IReadOnlyList<SimulationQuickScenarioOption> QuickScenarios { get; } = BuildQuickScenarios();

    public IReadOnlyList<SimulationSignalPresetOption> SignalPresets { get; } = BuildSignalPresets();

    public double PlaybackSpeed
    {
        get => _playbackSpeed;
        set => SetProperty(ref _playbackSpeed, Math.Clamp(value, 0.25, 500));
    }

    public double PlaybackSpeedSlider
    {
        get => PlaybackSpeed;
        set
        {
            var rounded = Math.Round(Math.Clamp(value, 1, 120), MidpointRounding.AwayFromZero);
            if (Math.Abs(PlaybackSpeed - rounded) < double.Epsilon)
            {
                return;
            }

            PlaybackSpeed = rounded;
            OnPropertyChanged(nameof(PlaybackSpeedSlider));
        }
    }

    public int SimulationStepSeconds
    {
        get => _simulationStepSeconds;
        set => SetProperty(ref _simulationStepSeconds, Math.Max(1, value));
    }

    public double SimulationStepSecondsSlider
    {
        get => SimulationStepSeconds;
        set
        {
            var rounded = Math.Max(1, (int)Math.Round(value, MidpointRounding.AwayFromZero));
            if (SimulationStepSeconds == rounded)
            {
                return;
            }

            SimulationStepSeconds = rounded;
            OnPropertyChanged(nameof(SimulationStepSecondsSlider));
        }
    }

    public int PlanningCycleCount
    {
        get => _planningCycleCount;
        set => SetProperty(ref _planningCycleCount, Math.Max(1, value));
    }

    public double PlanningCycleCountSlider
    {
        get => PlanningCycleCount;
        set
        {
            var rounded = Math.Max(1, (int)Math.Round(value, MidpointRounding.AwayFromZero));
            if (PlanningCycleCount == rounded)
            {
                return;
            }

            PlanningCycleCount = rounded;
            OnPropertyChanged(nameof(PlanningCycleCountSlider));
        }
    }

    public double TimelineZoom
    {
        get => _timelineZoom;
        set
        {
            if (SetProperty(ref _timelineZoom, Math.Clamp(value, 1, 24)))
            {
                ApplyViewport(centerTime: ResolveViewportCenter());
                RefreshViewportMetadata();
            }
        }
    }

    public bool AutoScrollEnabled
    {
        get => _autoScrollEnabled;
        set
        {
            if (!SetProperty(ref _autoScrollEnabled, value))
            {
                return;
            }

            if (value)
            {
                ApplyViewport(_session.TimeSource.CurrentTime);
            }

            RefreshViewportMetadata();
        }
    }

    public string SessionSummary
    {
        get => _sessionSummary;
        private set => SetProperty(ref _sessionSummary, value);
    }

    public string ActiveQuickScenarioTitle
    {
        get => _activeQuickScenarioTitle;
        private set => SetProperty(ref _activeQuickScenarioTitle, value);
    }

    public string ActiveSignalPresetTitle
    {
        get => _activeSignalPresetTitle;
        private set => SetProperty(ref _activeSignalPresetTitle, value);
    }

    public string ViewportSummary
    {
        get => _viewportSummary;
        private set => SetProperty(ref _viewportSummary, value);
    }

    public string TimelineRangeLabel
    {
        get => _timelineRangeLabel;
        private set => SetProperty(ref _timelineRangeLabel, value);
    }

    public string EnvironmentSnapshotSummary
    {
        get => _environmentSnapshotSummary;
        private set => SetProperty(ref _environmentSnapshotSummary, value);
    }

    public string DriftStatusSummary
    {
        get => _driftStatusSummary;
        private set => SetProperty(ref _driftStatusSummary, value);
    }

    public string SampleSelectionSummary
    {
        get => _sampleSelectionSummary;
        private set => SetProperty(ref _sampleSelectionSummary, value);
    }

    public string SelectedSampleReason
    {
        get => _selectedSampleReason;
        private set => SetProperty(ref _selectedSampleReason, value);
    }

    public string SelectedSampleAdjustmentSummary
    {
        get => _selectedSampleAdjustmentSummary;
        private set => SetProperty(ref _selectedSampleAdjustmentSummary, value);
    }

    public string SelectedCycleVisualSummary
    {
        get => _selectedCycleVisualSummary;
        private set => SetProperty(ref _selectedCycleVisualSummary, value);
    }

    public string SelectedCycleKeyFacts
    {
        get => _selectedCycleKeyFacts;
        private set => SetProperty(ref _selectedCycleKeyFacts, value);
    }

    public SimulationCycleBandViewModel? SelectedCycleBand
    {
        get => _selectedCycleBand;
        private set
        {
            if (SetProperty(ref _selectedCycleBand, value))
            {
                OnPropertyChanged(nameof(HasSelectedCycleBand));
            }
        }
    }

    public bool HasSelectedCycleBand => SelectedCycleBand is not null;

    public IReadOnlyList<string> TimelineTickLabels
    {
        get => _timelineTickLabels;
        private set => SetProperty(ref _timelineTickLabels, value);
    }

    public DateTime? TimelineViewStartLocal =>
        _sharedTimeAxis.MinLimit is double minTicks && minTicks > 0
            ? new DateTime((long)minTicks, DateTimeKind.Local)
            : null;

    public DateTime? TimelineViewEndLocal =>
        _sharedTimeAxis.MaxLimit is double maxTicks && maxTicks > 0
            ? new DateTime((long)maxTicks, DateTimeKind.Local)
            : null;

    public IReadOnlyList<ISeries> AirVolumeSeries
    {
        get => _airVolumeSeries;
        private set => SetProperty(ref _airVolumeSeries, value);
    }

    public IReadOnlyList<ISeries> EnvironmentSeries
    {
        get => _environmentSeries;
        private set => SetProperty(ref _environmentSeries, value);
    }

    public IReadOnlyList<ISeries> ModeSeries
    {
        get => _modeSeries;
        private set => SetProperty(ref _modeSeries, value);
    }

    public IReadOnlyList<ISeries> LevelSeries
    {
        get => _levelSeries;
        private set => SetProperty(ref _levelSeries, value);
    }

    public IReadOnlyList<ISeries> ActionSeries
    {
        get => _actionSeries;
        private set => SetProperty(ref _actionSeries, value);
    }

    public IReadOnlyList<Axis> TimeAxes
    {
        get => _timeAxes;
        private set => SetProperty(ref _timeAxes, value);
    }

    public IReadOnlyList<Axis> AirVolumeYAxes
    {
        get => _airVolumeYAxes;
        private set => SetProperty(ref _airVolumeYAxes, value);
    }

    public IReadOnlyList<Axis> ModeYAxes
    {
        get => _modeYAxes;
        private set => SetProperty(ref _modeYAxes, value);
    }

    public IReadOnlyList<Axis> LevelYAxes
    {
        get => _levelYAxes;
        private set => SetProperty(ref _levelYAxes, value);
    }

    public IReadOnlyList<Axis> ActionYAxes
    {
        get => _actionYAxes;
        private set => SetProperty(ref _actionYAxes, value);
    }

    public IReadOnlyList<RectangularSection> AirVolumeSections
    {
        get => _airVolumeSections;
        private set => SetProperty(ref _airVolumeSections, value);
    }

    public IReadOnlyList<RectangularSection> ModeSections
    {
        get => _modeSections;
        private set => SetProperty(ref _modeSections, value);
    }

    public IReadOnlyList<RectangularSection> LevelSections
    {
        get => _levelSections;
        private set => SetProperty(ref _levelSections, value);
    }

    public IReadOnlyList<RectangularSection> ActionSections
    {
        get => _actionSections;
        private set => SetProperty(ref _actionSections, value);
    }

    public IReadOnlyList<SimulationTimelinePoint> AirVolumeDemandPoints
    {
        get => _airVolumeDemandPoints;
        private set => SetProperty(ref _airVolumeDemandPoints, value);
    }

    public IReadOnlyList<SimulationTimelinePoint> AirVolumeExecutedPoints
    {
        get => _airVolumeExecutedPoints;
        private set => SetProperty(ref _airVolumeExecutedPoints, value);
    }

    public IReadOnlyList<SimulationTimelinePoint> AirVolumePlannedPoints
    {
        get => _airVolumePlannedPoints;
        private set => SetProperty(ref _airVolumePlannedPoints, value);
    }

    public IReadOnlyList<SimulationCycleBoundaryViewModel> TimelineCycleBoundaries
    {
        get => _timelineCycleBoundaries;
        private set => SetProperty(ref _timelineCycleBoundaries, value);
    }

    public ObservableCollection<SimulationKeyValueRowViewModel> SummaryRows { get; } = [];
    public ObservableCollection<SimulationEventRowViewModel> EventRows { get; } = [];
    public ObservableCollection<SimulationInstructionLogRowViewModel> InstructionRows { get; } = [];
    public ObservableCollection<SimulationSampleRowViewModel> SampleRows { get; } = [];
    public ObservableCollection<SimulationFanZoneViewModel> FanZones { get; } = [];
    public ObservableCollection<SimulationInletCardViewModel> AirInletCards { get; } = [];
    public ObservableCollection<SimulationCycleMetricViewModel> SelectedCycleMetrics { get; } = [];
    public ObservableCollection<SimulationInstructionEquipmentFilter> InstructionEquipmentFilters { get; } =
    [
        SimulationInstructionEquipmentFilter.CreateAll()
    ];

    public bool IsRunning => _session.Status == EnvironmentSimulationStatus.Running;
    public bool IsStopped => _session.Status == EnvironmentSimulationStatus.Stopped;

    public SimulationSampleRowViewModel? SelectedSample
    {
        get => _selectedSample;
        set
        {
            if (!SetProperty(ref _selectedSample, value))
            {
                return;
            }

            RefreshSelectedSampleDetails();
        }
    }

    public SimulationInstructionEquipmentFilter SelectedInstructionEquipment
    {
        get => _selectedInstructionEquipment;
        set
        {
            if (!SetProperty(ref _selectedInstructionEquipment, value ?? SimulationInstructionEquipmentFilter.CreateAll()))
            {
                return;
            }

            Replace(InstructionRows, BuildInstructionRows(_session.DispatchedCommands, _selectedInstructionEquipment.Key));
        }
    }

    public void Start()
    {
        EnsureSessionOptions();

        _session.Status = EnvironmentSimulationStatus.Running;
        ResetExecutionAnchor(DateTimeOffset.UtcNow);
        RaiseSessionFlags();
        RebuildProjection();
    }

    public void Pause()
    {
        _session.Status = EnvironmentSimulationStatus.Paused;
        ClearExecutionAnchor();
        RaiseSessionFlags();
        RebuildProjection();
    }

    public void Reset()
    {
        _carryOverSteps = 0;
        _executionClockTime = null;
        ClearExecutionAnchor();
        ApplyDefaultTestOverrides();
        _session = CreateSession(SimulationInput.ToScenario(), SignalInput.ToSignalProfile());
        RaiseSessionFlags();
        RebuildProjection(resetViewport: true);
    }

    public void ApplyDefaultTestOverrides()
    {
        SimulationInput.CurrentQuantity = 40000;
    }

    public void ApplyQuickScenario(string key)
    {
        var option = QuickScenarios.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
        if (option is null)
        {
            return;
        }

        SimulationInput.Load(option.CreateScenario(_configuration));
        ActiveQuickScenarioTitle = option.Title;

        if (!string.IsNullOrWhiteSpace(option.SignalPresetKey))
        {
            ApplySignalPreset(option.SignalPresetKey);
            return;
        }

        ApplyInput();
    }

    public void ApplySignalPreset(string key)
    {
        var option = SignalPresets.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
        if (option is null)
        {
            return;
        }

        option.Apply(SignalInput);
        ActiveSignalPresetTitle = option.Title;
        ApplyInput();
    }

    public void ApplyInput()
    {
        _session.InputSource.Update(
            SimulationInput.ToScenario(),
            SignalInput.ToSignalProfile(),
            _session.TimeSource.CurrentTime);
        RebuildProjection();
    }

    public void StepOnce()
    {
        EnsureSessionOptions();
        _engine.Step(_session);
        if (_executionClockTime is null && _session.LastTickResult is not null)
        {
            _executionClockTime = _session.LastTickResult.Timestamp;
        }

        DispatchInstructionsUpTo(_session.TimeSource.CurrentTime);
        ClearExecutionAnchor();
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

    public void AdvanceInstructionDisplay(DateTimeOffset utcNow)
    {
        if (_session.Status != EnvironmentSimulationStatus.Running)
        {
            return;
        }

        if (_executionClockTime is null)
        {
            _executionClockTime = _session.LastTickResult?.Timestamp ?? _session.Options.StartTime;
        }

        if (_executionAnchorUtc is null || _executionAnchorTime is null)
        {
            ResetExecutionAnchor(utcNow);
        }

        var elapsed = utcNow - _executionAnchorUtc!.Value;
        if (elapsed <= TimeSpan.Zero)
        {
            return;
        }

        var targetTime = _executionAnchorTime!.Value.AddSeconds(elapsed.TotalSeconds * PlaybackSpeed);
        if (targetTime <= _executionClockTime.Value)
        {
            return;
        }

        DispatchInstructionsUpTo(targetTime);
        _executionClockTime = targetTime;
        Replace(SummaryRows, BuildSummaryRows(_session.LastTickResult, _session.TimeSource.CurrentTime));
    }

    public void ZoomIn() => TimelineZoom += 1;

    public void ZoomOut() => TimelineZoom -= 1;

    public void CenterOnCurrent()
    {
        AutoScrollEnabled = true;
        ApplyViewport(_session.TimeSource.CurrentTime);
        RefreshViewportMetadata();
    }

    public void ZoomAt(double anchorRatio, double factor)
    {
        var minTicks = (long)(_sharedTimeAxis.MinLimit ?? 0);
        var maxTicks = (long)(_sharedTimeAxis.MaxLimit ?? 0);
        if (maxTicks <= minTicks)
        {
            ApplyViewport(_session.TimeSource.CurrentTime);
            RefreshViewportMetadata();
            return;
        }

        anchorRatio = Math.Clamp(anchorRatio, 0.0, 1.0);
        factor = Math.Clamp(factor, 0.2, 5.0);

        var currentRange = maxTicks - minTicks;
        var minRange = TimeSpan.FromSeconds(20).Ticks;
        var maxRange = TimeSpan.FromHours(12).Ticks;
        var targetRange = (long)Math.Clamp(currentRange * factor, minRange, maxRange);
        var anchorTick = minTicks + (long)(currentRange * anchorRatio);
        var newMin = anchorTick - (long)(targetRange * anchorRatio);
        var newMax = newMin + targetRange;

        ClampViewport(ref newMin, ref newMax, targetRange);

        _sharedTimeAxis.MinLimit = newMin;
        _sharedTimeAxis.MaxLimit = newMax;
        _lastCenteredTime = new DateTimeOffset(new DateTime((newMin + newMax) / 2, DateTimeKind.Local));
        _timelineZoom = Math.Clamp(16d / TimeSpan.FromTicks(targetRange).TotalMinutes, 1, 24);
        OnPropertyChanged(nameof(TimelineZoom));
        RaiseViewportChanged();
        RefreshViewportMetadata();
    }

    public void Pan(double deltaRatio)
    {
        var minTicks = (long)(_sharedTimeAxis.MinLimit ?? 0);
        var maxTicks = (long)(_sharedTimeAxis.MaxLimit ?? 0);
        if (maxTicks <= minTicks)
        {
            return;
        }

        var range = maxTicks - minTicks;
        var delta = (long)(range * deltaRatio);
        var newMin = minTicks + delta;
        var newMax = maxTicks + delta;

        ClampViewport(ref newMin, ref newMax, range);

        AutoScrollEnabled = false;
        _sharedTimeAxis.MinLimit = newMin;
        _sharedTimeAxis.MaxLimit = newMax;
        _lastCenteredTime = new DateTimeOffset(new DateTime((newMin + newMax) / 2, DateTimeKind.Local));
        RaiseViewportChanged();
        RefreshViewportMetadata();
    }

    private EnvironmentSimulationSession CreateSession(
        EnvironmentControlScenario scenario,
        EnvironmentSimulationSignalProfile signalProfile)
    {
        var startTime = DateTimeOffset.Now;
        var session = _engine.CreateSession(
            _configuration,
            scenario,
            signalProfile,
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

        session.Status = EnvironmentSimulationStatus.Stopped;
        return session;
    }

    private void EnsureSessionOptions()
    {
        _session.InputSource.Update(SimulationInput.ToScenario(), SignalInput.ToSignalProfile());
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

        OnPropertyChanged(nameof(SimulationStepSecondsSlider));
        OnPropertyChanged(nameof(PlaybackSpeedSlider));
        OnPropertyChanged(nameof(PlanningCycleCountSlider));
    }

    private void RebuildProjection(bool resetViewport = false)
    {
        var history = _session.TickHistory.OrderBy(item => item.Timestamp).ToList();
        var tick = _session.LastTickResult;
        var now = _session.TimeSource.CurrentTime;
        var committedCycles = tick is null ? [] : CollectCommittedCycles(history, tick);
        var futureCycles = tick is null ? [] : CollectFuturePlannedCycles(tick);
        var cycles = tick is null ? [] : MergeTimelineCycles(committedCycles, futureCycles);
        var commands = cycles.SelectMany(item => item.Commands).OrderBy(item => item.Timestamp).ToList();

        RebuildLevelCodeMap(history, cycles);
        TimelineRangeLabel = BuildTimelineRangeLabel(history, cycles, commands, now);
        UpdateTimelineBounds(history, cycles, commands, now);

        AirVolumeSeries = tick is null ? [] : BuildAirVolumeSeries(history, cycles);
        EnvironmentSeries = tick is null ? [] : BuildEnvironmentSeries(history);
        ModeSeries = tick is null ? [] : BuildModeSeries(history, cycles);
        LevelSeries = tick is null ? [] : BuildLevelSeries(history, cycles);
        ActionSeries = tick is null ? [] : BuildDetailedActionSeries(commands);
        AirVolumeDemandPoints = BuildAirVolumeDemandPoints(history);
        AirVolumeExecutedPoints = BuildAirVolumeExecutedPoints(committedCycles);
        AirVolumePlannedPoints = BuildAirVolumePlannedPoints(futureCycles);
        TimelineCycleBoundaries = BuildCycleBoundaries(cycles);

        var sections = BuildSections(cycles, now, tick is not null);
        AirVolumeSections = sections.WithCycles;
        ModeSections = sections.CurrentOnly;
        LevelSections = sections.CurrentOnly;
        ActionSections = sections.CurrentOnly;

        Replace(SummaryRows, BuildSummaryRows(tick, now));
        Replace(EventRows, BuildEventRows(history));
        Replace(SampleRows, BuildSampleRows(history, _session.Options.StartTime));
        RestoreSelectedSample();
        RefreshInstructionLog();
        UpdateEnvironmentStatus(tick, now);

        SessionSummary = tick is null
            ? $"状态 {_session.Status}，模拟时间 {now:yyyy-MM-dd HH:mm:ss}，尚未生成规划。可先应用快捷场景，再单步推进或启动模拟。"
            : $"状态 {_session.Status}，模拟时间 {now:yyyy-MM-dd HH:mm:ss}，步长 {SimulationStepSeconds}s，倍速 {PlaybackSpeed:0.##}x，预规划 {PlanningCycleCount} 个周期，历史 {history.Count} 条，已显示指令 {_session.DispatchedCommands.Count} 条，当前场景 {ActiveQuickScenarioTitle}，漂移模板 {ActiveSignalPresetTitle}。";

        if (resetViewport || _lastCenteredTime is null || AutoScrollEnabled)
        {
            ApplyViewport(now);
        }

        RefreshViewportMetadata();
    }

    private static List<EnvironmentControlCycle> CollectCommittedCycles(
        IReadOnlyList<EnvironmentControlTickResult> history,
        EnvironmentControlTickResult? lastTick)
    {
        if (lastTick is null)
        {
            return [];
        }

        var map = new Dictionary<long, EnvironmentControlCycle>();

        void AddCycle(EnvironmentControlCycle? cycle)
        {
            if (cycle is null)
            {
                return;
            }

            map[cycle.StartTime.UtcTicks] = cycle;
        }

        // Historical ticks keep only the cycle actually being executed at that moment.
        foreach (var tick in history)
        {
            if (tick.CurrentCycle is { } cycle && cycle.StartTime <= lastTick.Timestamp)
            {
                AddCycle(cycle);
            }
        }

        AddCycle(lastTick.CurrentCycle);

        // Frozen cycles are immutable and can be appended to the committed curve.
        foreach (var cycle in lastTick.PlannedCycles.Where(cycle => cycle.IsFrozen && cycle.EndTime > lastTick.Timestamp))
        {
            AddCycle(cycle);
        }

        return map.Values
            .OrderBy(item => item.StartTime)
            .ThenBy(item => item.CycleSequence)
            .ToList();
    }

    private static List<EnvironmentControlCycle> CollectFuturePlannedCycles(EnvironmentControlTickResult lastTick) =>
        lastTick.PlannedCycles
            .Where(cycle => !cycle.IsFrozen && cycle.EndTime > lastTick.Timestamp)
            .OrderBy(cycle => cycle.StartTime)
            .ThenBy(cycle => cycle.CycleSequence)
            .ToList();

    private static List<EnvironmentControlCycle> MergeTimelineCycles(
        IReadOnlyList<EnvironmentControlCycle> committedCycles,
        IReadOnlyList<EnvironmentControlCycle> futureCycles)
    {
        var map = new Dictionary<long, EnvironmentControlCycle>();

        foreach (var cycle in committedCycles)
        {
            map[cycle.StartTime.UtcTicks] = cycle;
        }

        foreach (var cycle in futureCycles)
        {
            map[cycle.StartTime.UtcTicks] = cycle;
        }

        return map.Values
            .OrderBy(item => item.StartTime)
            .ThenBy(item => item.CycleSequence)
            .ToList();
    }

    private void ApplyViewport(DateTimeOffset centerTime)
    {
        _lastCenteredTime = centerTime;

        var visibleMinutes = 16d / TimelineZoom;
        var halfWindow = TimeSpan.FromMinutes(Math.Max(0.5, visibleMinutes / 2d));
        _sharedTimeAxis.MinLimit = centerTime.Subtract(halfWindow).Ticks;
        _sharedTimeAxis.MaxLimit = centerTime.Add(halfWindow).Ticks;
        _sharedTimeAxis.UnitWidth = TimeSpan.FromSeconds(1).Ticks;
        RaiseViewportChanged();
    }

    private DateTimeOffset ResolveViewportCenter() =>
        AutoScrollEnabled
            ? _session.TimeSource.CurrentTime
            : _lastCenteredTime ?? _session.TimeSource.CurrentTime;

    private void UpdateViewportSummary()
    {
        var visibleMinTicks = _sharedTimeAxis.MinLimit ?? 0;
        var visibleMaxTicks = _sharedTimeAxis.MaxLimit ?? 0;

        if (visibleMinTicks <= 0 || visibleMaxTicks <= visibleMinTicks)
        {
            ViewportSummary = "滚轮缩放，按住左键拖动平移，点击“回到当前”可重置视窗。";
            return;
        }

        var visibleStart = new DateTime((long)visibleMinTicks);
        var visibleEnd = new DateTime((long)visibleMaxTicks);
        ViewportSummary =
            $"视窗 {visibleStart:HH:mm:ss} - {visibleEnd:HH:mm:ss}，跨度 {(visibleEnd - visibleStart).TotalMinutes:0.##} 分钟；滚轮缩放，左键拖动平移。";
        return;
    }

    private IReadOnlyList<ISeries> BuildAirVolumeSeries(
        IReadOnlyList<EnvironmentControlTickResult> history,
        IReadOnlyList<EnvironmentControlCycle> cycles)
    {
        var demandHistory = history
            .Where(item => item.DemandAirVolume is not null)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, item.DemandAirVolume!.Value))
            .ToArray();

        var plannedHistory = history
            .Where(item => item.PlannedAirVolume is not null)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, item.PlannedAirVolume!.Value))
            .ToArray();

        var futurePlan = BuildStepPoints(
            cycles,
            cycle => cycle.PlannedAirVolume);

        var cycleTargets = cycles
            .Select(cycle => new DateTimePoint(cycle.StartTime.LocalDateTime, cycle.TargetAirVolume))
            .ToArray();

        var maxAirVolume = demandHistory.Select(item => item.Value is null ? 0d : (double)item.Value.Value)
            .Concat(plannedHistory.Select(item => item.Value is null ? 0d : (double)item.Value.Value))
            .Concat(futurePlan.Select(item => item.Value is null ? 0d : (double)item.Value.Value))
            .DefaultIfEmpty(1d)
            .Max();

        _airVolumeAxis.MaxLimit = Math.Max(10, Math.Ceiling(maxAirVolume * 1.15));

        return
        [
            new LineSeries<DateTimePoint>
            {
                Name = "需求曲线",
                Values = demandHistory,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0xD9, 0x6C, 0x06), 2.5f),
                LineSmoothness = 0,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"风量 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            },
            new LineSeries<DateTimePoint>
            {
                Name = "执行曲线",
                Values = plannedHistory,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0x11, 0x7A, 0x65), 2.5f),
                LineSmoothness = 0,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"风量 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            },
            new StepLineSeries<DateTimePoint>
            {
                Name = "未来规划",
                Values = futurePlan,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0x34, 0x98, 0xDB), 3f),
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"风量 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            },
            new ScatterSeries<DateTimePoint>
            {
                Name = "周期目标",
                Values = cycleTargets,
                GeometrySize = 10,
                Fill = new SolidColorPaint(new SKColor(0x8E, 0x44, 0xAD)),
                Stroke = null,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"目标 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            }
        ];
    }

    private static IReadOnlyList<SimulationTimelinePoint> BuildAirVolumeDemandPoints(
        IReadOnlyList<EnvironmentControlTickResult> history) =>
        history
            .Where(item => item.DemandAirVolume is not null)
            .Select(item => new SimulationTimelinePoint(item.Timestamp.LocalDateTime, item.DemandAirVolume!.Value))
            .ToList();

    private static IReadOnlyList<SimulationTimelinePoint> BuildAirVolumeExecutedPoints(
        IReadOnlyList<EnvironmentControlCycle> cycles) =>
        BuildStepPoints(cycles, cycle => cycle.PlannedAirVolume)
            .Where(item => item.Value is not null)
            .Select(item => new SimulationTimelinePoint(item.DateTime, item.Value!.Value))
            .ToList();

    private static IReadOnlyList<SimulationTimelinePoint> BuildAirVolumePlannedPoints(
        IReadOnlyList<EnvironmentControlCycle> cycles) =>
        BuildStepPoints(cycles, cycle => cycle.PlannedAirVolume)
            .Where(item => item.Value is not null)
            .Select(item => new SimulationTimelinePoint(item.DateTime, item.Value!.Value))
            .ToList();

    private static IReadOnlyList<SimulationCycleBoundaryViewModel> BuildCycleBoundaries(
        IReadOnlyList<EnvironmentControlCycle> cycles) =>
        cycles
            .OrderBy(item => item.StartTime)
            .Select(item => new SimulationCycleBoundaryViewModel(
                item.CycleSequence,
                item.StartTime.LocalDateTime,
                item.EndTime.LocalDateTime,
                item.IsFrozen))
            .ToList();

    private IReadOnlyList<ISeries> BuildModeSeries(
        IReadOnlyList<EnvironmentControlTickResult> history,
        IReadOnlyList<EnvironmentControlCycle> cycles)
    {
        var desiredHistory = history
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, ModeToCode(item.DesiredMode)))
            .ToArray();
        var actualHistory = history
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, ModeToCode(item.Mode)))
            .ToArray();
        var futurePlan = BuildStepPoints(cycles, cycle => ModeToCode(cycle.Mode));

        return
        [
            BuildStepSeries("期望模式", desiredHistory, new SKColor(0xF5, 0xA6, 0x23)),
            BuildStepSeries("实际模式", actualHistory, new SKColor(0xE6, 0x7E, 0x22)),
            BuildStepSeries("规划模式", futurePlan, new SKColor(0x34, 0x98, 0xDB))
        ];
    }

    private IReadOnlyList<ISeries> BuildEnvironmentSeries(IReadOnlyList<EnvironmentControlTickResult> history)
    {
        var indoorTemperature = history
            .Where(item => item.InputFrame.IndoorAvgTemp is not null)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, item.InputFrame.IndoorAvgTemp!.Value))
            .ToArray();
        var outdoorTemperature = history
            .Where(item => item.InputFrame.OutdoorTemp is not null)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, item.InputFrame.OutdoorTemp!.Value))
            .ToArray();
        var humidity = history
            .Where(item => item.InputFrame.Humidity is not null)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, item.InputFrame.Humidity!.Value))
            .ToArray();
        var pressure = history
            .Where(item => item.InputFrame.Pressure is not null)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, item.InputFrame.Pressure!.Value))
            .ToArray();

        return
        [
            new LineSeries<DateTimePoint>
            {
                Name = "舍内温度",
                Values = indoorTemperature,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0xC0, 0x39, 0x2B), 2.4f),
                LineSmoothness = 0,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"温度 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            },
            new LineSeries<DateTimePoint>
            {
                Name = "室外温度",
                Values = outdoorTemperature,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0x2E, 0x86, 0xC1), 2.4f),
                LineSmoothness = 0,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"温度 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            },
            new LineSeries<DateTimePoint>
            {
                Name = "湿度",
                Values = humidity,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0x16, 0xA0, 0x85), 2.4f),
                LineSmoothness = 0,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"湿度 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            },
            new LineSeries<DateTimePoint>
            {
                Name = "负压",
                Values = pressure,
                GeometrySize = 0,
                GeometryFill = null,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(0x8E, 0x44, 0xAD), 2.4f),
                LineSmoothness = 0,
                XToolTipLabelFormatter = point => FormatTooltipTime(point),
                YToolTipLabelFormatter = point => $"负压 {point.Coordinate.PrimaryValue:0.##}",
                AnimationsSpeed = TimeSpan.Zero
            }
        ];
    }

    private IReadOnlyList<ISeries> BuildLevelSeries(
        IReadOnlyList<EnvironmentControlTickResult> history,
        IReadOnlyList<EnvironmentControlCycle> cycles)
    {
        var requested = history
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, LevelToCode(item.RequestedLevel)))
            .ToArray();
        var executed = history
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, LevelToCode(item.Level)))
            .ToArray();
        var future = BuildStepPoints(cycles, cycle => LevelToCode(cycle.Level));

        var maxLevelCode = Math.Max(1, _levelCodeMap.Values.DefaultIfEmpty(1).Max());
        _levelAxis.MaxLimit = maxLevelCode + 0.5;

        return
        [
            BuildStepSeries("请求档位", requested, new SKColor(0x8E, 0x44, 0xAD)),
            BuildStepSeries("执行档位", executed, new SKColor(0x24, 0x71, 0xA3)),
            BuildStepSeries("规划档位", future, new SKColor(0x16, 0xA0, 0x85))
        ];
    }

    private IReadOnlyList<ISeries> BuildActionSeries(IReadOnlyList<ControlCommand> commands)
    {
        var airInlet = commands
            .Where(item => item.EquipmentType == ControlledEquipmentType.AirInlet)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, 3))
            .ToArray();
        var fixedFan = commands
            .Where(item => item.EquipmentType == ControlledEquipmentType.FixedFanGroup)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, 2))
            .ToArray();
        var variableFan = commands
            .Where(item => item.EquipmentType == ControlledEquipmentType.VariableFanGroup)
            .Select(item => new DateTimePoint(item.Timestamp.LocalDateTime, 1))
            .ToArray();

        return
        [
            BuildScatterSeries("风窗动作", airInlet, new SKColor(0x1F, 0x61, 0x8D)),
            BuildScatterSeries("定速风机动作", fixedFan, new SKColor(0x11, 0x78, 0x64)),
            BuildScatterSeries("变频风机动作", variableFan, new SKColor(0x7D, 0x3C, 0x98))
        ];
    }

    private SimulationSections BuildSections(
        IReadOnlyList<EnvironmentControlCycle> cycles,
        DateTimeOffset now,
        bool hasTick)
    {
        if (!hasTick)
        {
            return new SimulationSections([], []);
        }

        var currentLine = new RectangularSection
        {
            Xi = now.Ticks,
            Xj = now.AddSeconds(1).Ticks,
            Fill = new SolidColorPaint(new SKColor(0xC0, 0x39, 0x2B, 180)),
            Stroke = null
        };

        var withCycles = new RectangularSection[] { currentLine };
        var currentOnly = new RectangularSection[] { currentLine };
        return new SimulationSections(withCycles, currentOnly);
    }

    private void RebuildLevelCodeMap(
        IReadOnlyList<EnvironmentControlTickResult> history,
        IReadOnlyList<EnvironmentControlCycle> cycles)
    {
        var levels = history
            .SelectMany(item => new[] { item.RequestedLevel, item.Level })
            .Concat(cycles.Select(item => item.Level))
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(SortLevelToken)
            .ToList();

        _levelCodeMap.Clear();
        for (var index = 0; index < levels.Count; index++)
        {
            _levelCodeMap[levels[index]!] = index + 1;
        }
    }

    private static string BuildTimelineRangeLabel(
        IReadOnlyList<EnvironmentControlTickResult> history,
        IReadOnlyList<EnvironmentControlCycle> cycles,
        IReadOnlyList<ControlCommand> commands,
        DateTimeOffset now)
    {
        var allTimes = history.Select(item => item.Timestamp)
            .Concat(cycles.Select(item => item.StartTime))
            .Concat(cycles.Select(item => item.EndTime))
            .Concat(commands.Select(item => item.Timestamp))
            .DefaultIfEmpty(now)
            .OrderBy(item => item)
            .ToList();

        return $"全时段 {allTimes[0]:HH:mm:ss} - {allTimes[^1]:HH:mm:ss}";
    }

    private void RefreshViewportMetadata()
    {
        var minTicks = _sharedTimeAxis.MinLimit ?? 0;
        var maxTicks = _sharedTimeAxis.MaxLimit ?? 0;

        if (minTicks <= 0 || maxTicks <= minTicks)
        {
            ViewportSummary = "滚轮缩放，按住左键拖动平移，点击“回到当前”可重置视窗。";
            TimelineTickLabels = ["", "", "", "", "", "", ""];
            return;
        }

        var start = new DateTime((long)minTicks);
        var end = new DateTime((long)maxTicks);
        ViewportSummary =
            $"视窗 {start:HH:mm:ss} - {end:HH:mm:ss}，跨度 {(end - start).TotalMinutes:0.##} 分钟；滚轮缩放，左键拖动平移。";
        TimelineTickLabels = BuildTimelineTickLabels(start, end);
    }

    private IReadOnlyList<SimulationKeyValueRowViewModel> BuildSummaryRows(EnvironmentControlTickResult? tick, DateTimeOffset now)
    {
        var executionNow = _executionClockTime ?? tick?.Timestamp ?? now;
        var remainingCommands = Math.Max(_session.CommandScheduleState.Commands.Count - _session.CommandScheduleState.NextCommandIndex, 0);
        var nextCommand = _session.CommandScheduleState.NextCommandIndex >= 0
            && _session.CommandScheduleState.NextCommandIndex < _session.CommandScheduleState.Commands.Count
                ? _session.CommandScheduleState.Commands[_session.CommandScheduleState.NextCommandIndex]
                : null;

        if (tick is null)
        {
            return
            [
                new SimulationKeyValueRowViewModel("模拟时间", now.ToString("yyyy-MM-dd HH:mm:ss")),
                new SimulationKeyValueRowViewModel("执行时钟", executionNow.ToString("yyyy-MM-dd HH:mm:ss.fff")),
                new SimulationKeyValueRowViewModel("状态", _session.Status.ToString()),
                new SimulationKeyValueRowViewModel("说明", "尚未生成 Tick，可以先单步推进或启动模拟。"),
                new SimulationKeyValueRowViewModel("待执行命令", remainingCommands.ToString()),
                new SimulationKeyValueRowViewModel("动态漂移", SignalInput.BuildRateSummary())
            ];
        }

        var cycle = tick.CurrentCycle;

        return
        [
            new SimulationKeyValueRowViewModel("模拟时间", now.ToString("yyyy-MM-dd HH:mm:ss")),
            new SimulationKeyValueRowViewModel("执行时钟", executionNow.ToString("yyyy-MM-dd HH:mm:ss.fff")),
            new SimulationKeyValueRowViewModel("状态", _session.Status.ToString()),
            new SimulationKeyValueRowViewModel("目标温度", FormatNumber(tick.Context.TargetTemperature)),
            new SimulationKeyValueRowViewModel("舒适温度", FormatNumber(tick.Context.ComfortTemperature)),
            new SimulationKeyValueRowViewModel("纵向启动温度", FormatNumber(tick.Context.StartLongWindTemperature)),
            new SimulationKeyValueRowViewModel("期望模式", FormatModeName(tick.DesiredMode)),
            new SimulationKeyValueRowViewModel("实际模式", FormatModeName(tick.Mode)),
            new SimulationKeyValueRowViewModel("请求档位", tick.RequestedLevel ?? "-"),
            new SimulationKeyValueRowViewModel("执行档位", tick.Level ?? "-"),
            new SimulationKeyValueRowViewModel("执行阶段", FormatExecutionPhase(tick.ExecutionPhase)),
            new SimulationKeyValueRowViewModel("需求风量", FormatNumber(tick.DemandAirVolume)),
            new SimulationKeyValueRowViewModel("计划风量", FormatNumber(tick.PlannedAirVolume)),
                new SimulationKeyValueRowViewModel("当前周期", cycle is null ? "-" : $"#{cycle.CycleSequence} {cycle.StartTime:HH:mm:ss}-{cycle.EndTime:HH:mm:ss}"),
            new SimulationKeyValueRowViewModel("周期内调整", cycle is null ? "-" : FormatCycleAdjustment(cycle)),
            new SimulationKeyValueRowViewModel("冻结提前量", $"{tick.StateAfter.FreezeLeadTime.TotalSeconds:0}s"),
            new SimulationKeyValueRowViewModel("风窗开度", cycle is null ? "-" : $"{cycle.AirInletOpeningPercent:0.##}%"),
            new SimulationKeyValueRowViewModel("变频频率", cycle is null ? "-" : $"{cycle.VariableFanFrequency} Hz"),
            new SimulationKeyValueRowViewModel("过渡最小风量", FormatNumber(tick.Context.TransitionalMinAirVolume)),
            new SimulationKeyValueRowViewModel("过渡最大风量", FormatNumber(tick.Context.TransitionalMaxAirVolume)),
            new SimulationKeyValueRowViewModel("最小通风基准", FormatNumber(tick.Context.MinimumVentilationBase)),
            new SimulationKeyValueRowViewModel("延时状态", DescribeTransitionDelay(tick)),
            new SimulationKeyValueRowViewModel("待执行命令", remainingCommands.ToString()),
            new SimulationKeyValueRowViewModel("下条指令", nextCommand is null ? "-" : $"{nextCommand.Timestamp:HH:mm:ss.fff} {FormatCommandLabel(nextCommand)}"),
            new SimulationKeyValueRowViewModel("已显示指令", _session.DispatchedCommands.Count.ToString()),
            new SimulationKeyValueRowViewModel("动态漂移", SignalInput.BuildRateSummary()),
            new SimulationKeyValueRowViewModel("原因", tick.Reason ?? "-")
        ];
    }

    private static IReadOnlyList<SimulationEventRowViewModel> BuildEventRows(IReadOnlyList<EnvironmentControlTickResult> history) =>
        history
            .SelectMany(item => item.Events)
            .OrderByDescending(item => item.Timestamp)
            .Take(40)
            .Select(item => new SimulationEventRowViewModel(
                item.Timestamp.ToString("HH:mm:ss"),
                item.Type.ToString(),
                item.Label ?? "-",
                item.Details ?? "-"))
            .ToList();

    private static IReadOnlyList<SimulationSampleRowViewModel> BuildSampleRows(
        IReadOnlyList<EnvironmentControlTickResult> history,
        DateTimeOffset sessionStartTime) =>
        history
            .OrderByDescending(item => item.Timestamp)
            .Select(item =>
            {
                var cycle = item.CurrentCycle;
                var elapsed = item.Timestamp - sessionStartTime;
                return new SimulationSampleRowViewModel(
                    item.Timestamp,
                    item.Timestamp.ToString("HH:mm:ss"),
                    $"{Math.Max(0, elapsed.TotalMinutes):0.0} min",
                    FormatModeName(item.Mode),
                    item.Level ?? "-",
                    item.RequestedLevel ?? "-",
                    FormatExecutionPhase(item.ExecutionPhase),
                    $"{FormatNumber(item.InputFrame.IndoorAvgTemp)} °C",
                    item.PlannedAirVolume is null ? "-" : $"{item.PlannedAirVolume.Value:0.##}",
                    cycle is null ? "-" : FormatCycleAdjustment(cycle),
                    cycle is null ? "-" : $"#{cycle.CycleSequence} {cycle.StartTime:HH:mm:ss}-{cycle.EndTime:HH:mm:ss}",
                    item.Reason ?? "-",
                    item);
            })
            .ToList();

    private void RestoreSelectedSample()
    {
        var selectedTimestamp = SelectedSample?.Timestamp ?? _session.LastTickResult?.Timestamp;
        var next = selectedTimestamp is null
            ? SampleRows.FirstOrDefault()
            : SampleRows.FirstOrDefault(item => item.Timestamp == selectedTimestamp.Value) ?? SampleRows.FirstOrDefault();

        if (!ReferenceEquals(SelectedSample, next))
        {
            SelectedSample = next;
            return;
        }

        RefreshSelectedSampleDetails();
    }

    private void RefreshSelectedSampleDetails()
    {
        if (SelectedSample?.Tick is not { } tick)
        {
            SampleSelectionSummary = "还没有采样点，先单步推进或启动模拟。";
            SelectedSampleReason = "生成采样点后，这里会显示当前样本的控制原因。";
            SelectedSampleAdjustmentSummary = "当前样本没有周期内调整。";
            SelectedCycleVisualSummary = "选中采样点后，这里会显示当前周期的时序快照。";
            SelectedCycleKeyFacts = string.Empty;
            SelectedCycleBand = null;
            Replace(FanZones, []);
            Replace(AirInletCards, []);
            Replace(SelectedCycleMetrics, []);
            return;
        }

        var cycle = tick.CurrentCycle;
        SampleSelectionSummary = cycle is null
            ? $"采样 {tick.Timestamp:HH:mm:ss} | 模式 {FormatModeName(tick.Mode)} | 档位 {tick.Level ?? "-"}"
            : $"采样 {tick.Timestamp:HH:mm:ss} | 模式 {FormatModeName(cycle.Mode)} | 执行档 {cycle.Level ?? "-"} | 请求档 {tick.RequestedLevel ?? "-"} | 周期 #{cycle.CycleSequence}";
        SelectedSampleReason = tick.Reason ?? "当前样本没有额外原因说明。";
        SelectedSampleAdjustmentSummary = cycle is null
            ? "当前样本没有周期信息。"
            : cycle.WasAdjustedInCycle
                ? $"周期内调整：{cycle.InCycleAdjustmentSummary ?? "已动态改写当前周期"}"
                : "当前样本没有周期内调整。";
        RefreshSelectedCycleMetrics(tick, cycle);
        Replace(AirInletCards, BuildAirInletCards(tick));
        Replace(FanZones, BuildFanZones(tick));
    }

    private void RefreshSelectedCycleMetrics(EnvironmentControlTickResult tick, EnvironmentControlCycle? cycle)
    {
        if (cycle is null)
        {
            SelectedCycleVisualSummary = "当前样本没有命中周期。";
            SelectedCycleKeyFacts = string.Empty;
            SelectedCycleBand = null;
            Replace(SelectedCycleMetrics, []);
            return;
        }

        var totalSeconds = Math.Max(1, (cycle.EndTime - cycle.StartTime).TotalSeconds);
        var elapsedSeconds = Math.Clamp((tick.Timestamp - cycle.StartTime).TotalSeconds, 0, totalSeconds);
        var remainingSeconds = Math.Max(0, totalSeconds - elapsedSeconds);
        var baselineCycle = ResolveCycleExecutionBaseline(cycle);
        var baselineCycleSeconds = Math.Max(1, (baselineCycle.EndTime - baselineCycle.StartTime).TotalSeconds);
        var baselineFanOpenSeconds = baselineCycle.FanOpenDurationSeconds;
        var showOriginal =
            Math.Abs(baselineCycleSeconds - totalSeconds) > 0.5
            || baselineFanOpenSeconds != cycle.FanOpenDurationSeconds
            || Math.Abs(baselineCycle.PlannedAirVolume - cycle.PlannedAirVolume) >= 1;

        SelectedCycleVisualSummary =
            $"周期 #{cycle.CycleSequence}  {cycle.StartTime:HH:mm:ss} - {cycle.EndTime:HH:mm:ss}，当前时刻 {tick.Timestamp:HH:mm:ss}。";
        SelectedCycleKeyFacts = showOriginal
            ? $"开始执行：{baselineCycleSeconds:0}s 周期，开机 {baselineFanOpenSeconds}s；当前实时：{totalSeconds:0}s 周期，已运行 {elapsedSeconds:0}s，开机 {cycle.FanOpenDurationSeconds}s，结束 {cycle.EndTime:HH:mm:ss}"
            : $"当前实时：{totalSeconds:0}s 周期 | 已运行 {elapsedSeconds:0}s | 剩余 {remainingSeconds:0}s | " +
              $"开机 {cycle.FanOpenDurationSeconds}s ({Math.Clamp(cycle.FanOpenDurationSeconds / totalSeconds, 0, 1):P0}) | " +
              $"停机 {Math.Max(totalSeconds - cycle.FanOpenDurationSeconds, 0):0}s | 交替 {cycle.AlternateRunCount} | 风量 {cycle.PlannedAirVolume:0.##}";
        SelectedCycleBand = BuildCycleBand(
            tick,
            cycle,
            totalSeconds,
            elapsedSeconds,
            baselineCycleSeconds,
            baselineFanOpenSeconds);
        var plannedAirVolumeChange = (baselineCycle.PlannedAirVolume, cycle.PlannedAirVolume);
        var durationDeltaSeconds = (int)Math.Round(totalSeconds - baselineCycleSeconds, MidpointRounding.AwayFromZero);
        var fanOpenDeltaSeconds = cycle.FanOpenDurationSeconds - baselineFanOpenSeconds;

        Replace(
            SelectedCycleMetrics,
            BuildCycleMetrics(
                cycle,
                totalSeconds,
                baselineCycleSeconds,
                durationDeltaSeconds,
                baselineFanOpenSeconds,
                fanOpenDeltaSeconds,
                plannedAirVolumeChange));
    }

    private EnvironmentControlCycle ResolveCycleExecutionBaseline(EnvironmentControlCycle cycle)
    {
        var baselineTick = _session.TickHistory
            .Where(item => item.CurrentCycle is not null && item.CurrentCycle.CycleId == cycle.CycleId)
            .OrderBy(item => item.Timestamp)
            .FirstOrDefault();

        return baselineTick?.CurrentCycle ?? cycle;
    }

    private static IReadOnlyList<SimulationCycleMetricViewModel> BuildCycleMetrics(
        EnvironmentControlCycle cycle,
        double totalSeconds,
        double baselineCycleSeconds,
        int durationDeltaSeconds,
        int originalFanOpenSeconds,
        int fanOpenDeltaSeconds,
        (double Original, double Current)? plannedAirVolumeChange)
    {
        if (!cycle.WasAdjustedInCycle)
        {
            return
            [
                new SimulationCycleMetricViewModel(
                    "当前周期",
                    $"{totalSeconds:0}s",
                    $"开机 {cycle.FanOpenDurationSeconds}s | 结束 {cycle.EndTime:HH:mm:ss}",
                    "#2E4A62",
                    "#F5F9FC"),
                new SimulationCycleMetricViewModel(
                    "计划风量",
                    $"{cycle.PlannedAirVolume:0.##}",
                    $"当前执行风量 | 交替 {cycle.AlternateRunCount}",
                    "#1D6F42",
                    "#F3FBF6")
            ];
        }

        var metrics = new List<SimulationCycleMetricViewModel>
        {
            new(
                "周期结束",
                FormatDurationDelta(durationDeltaSeconds),
                $"执行起点 {cycle.StartTime.AddSeconds(baselineCycleSeconds):HH:mm:ss} -> 当前 {cycle.EndTime:HH:mm:ss}",
                durationDeltaSeconds <= 0 ? "#B45309" : "#1D4ED8",
                durationDeltaSeconds <= 0 ? "#FFF7ED" : "#EFF6FF")
        };

        if (plannedAirVolumeChange is { } volumeChange)
        {
            var delta = volumeChange.Current - volumeChange.Original;
            metrics.Add(new SimulationCycleMetricViewModel(
                "计划风量",
                FormatSignedNumber(delta),
                $"执行起点 {volumeChange.Original:0.##} -> 当前 {volumeChange.Current:0.##}",
                delta >= 0 ? "#B45309" : "#2563EB",
                delta >= 0 ? "#FFF7ED" : "#EFF6FF"));
        }
        else
        {
            metrics.Add(new SimulationCycleMetricViewModel(
                "计划风量",
                $"{cycle.PlannedAirVolume:0.##}",
                "当前实时计划风量",
                "#1D6F42",
                "#F3FBF6"));
        }

        metrics.Add(new SimulationCycleMetricViewModel(
            "开机段",
            fanOpenDeltaSeconds == 0 ? $"{cycle.FanOpenDurationSeconds}s" : FormatDurationDelta(fanOpenDeltaSeconds),
            $"执行起点 {originalFanOpenSeconds}s -> 当前 {cycle.FanOpenDurationSeconds}s",
            fanOpenDeltaSeconds > 0 ? "#B45309" : fanOpenDeltaSeconds < 0 ? "#2563EB" : "#2E4A62",
            fanOpenDeltaSeconds > 0 ? "#FFF7ED" : fanOpenDeltaSeconds < 0 ? "#EFF6FF" : "#F5F9FC"));

        return metrics;
    }

    private static SimulationCycleBandViewModel BuildCycleBand(
        EnvironmentControlTickResult tick,
        EnvironmentControlCycle cycle,
        double totalSeconds,
        double elapsedSeconds,
        double originalCycleSeconds,
        int originalFanOpenSeconds)
    {
        const double bandWidth = 720;
        const double cursorWidth = 2;
        var showOriginal = cycle.WasAdjustedInCycle
            && (Math.Abs(originalCycleSeconds - totalSeconds) > 0.5 || originalFanOpenSeconds != cycle.FanOpenDurationSeconds);
        var axisSeconds = Math.Max(totalSeconds, originalCycleSeconds);
        var originalLaneWidth = showOriginal
            ? Math.Clamp(originalCycleSeconds / axisSeconds, 0, 1) * bandWidth
            : 0;
        var currentLaneWidth = Math.Clamp(totalSeconds / axisSeconds, 0, 1) * bandWidth;

        var originalOpenWidth = showOriginal
            ? Math.Clamp(originalFanOpenSeconds / axisSeconds, 0, 1) * bandWidth
            : 0;
        var currentOpenWidth = Math.Clamp(cycle.FanOpenDurationSeconds / axisSeconds, 0, 1) * bandWidth;
        var currentCursorLeft = Math.Clamp(elapsedSeconds / axisSeconds, 0, 1) * bandWidth;
        var axisEndTime = cycle.StartTime.AddSeconds(axisSeconds);
        var originalDuty = Math.Clamp(originalFanOpenSeconds / Math.Max(originalCycleSeconds, 1), 0, 1);
        var currentDuty = Math.Clamp(cycle.FanOpenDurationSeconds / Math.Max(totalSeconds, 1), 0, 1);

        return new SimulationCycleBandViewModel(
            bandWidth,
            showOriginal,
            Math.Max(0, originalLaneWidth),
            Math.Max(0, originalOpenWidth),
            Math.Max(0, currentLaneWidth),
            Math.Max(0, currentOpenWidth),
            Math.Clamp(currentCursorLeft - (cursorWidth / 2), 0, Math.Max(0, bandWidth - cursorWidth)),
            Math.Clamp(currentCursorLeft - 28, 0, Math.Max(0, bandWidth - 56)),
            $"{cycle.StartTime:HH:mm:ss}",
            $"{tick.Timestamp:HH:mm:ss}",
            showOriginal
                ? $"{cycle.StartTime:HH:mm:ss} - {cycle.StartTime.AddSeconds(originalCycleSeconds):HH:mm:ss} | 占空比 {originalDuty:P0}"
                : string.Empty,
            $"{cycle.StartTime:HH:mm:ss} - {cycle.EndTime:HH:mm:ss} | 占空比 {currentDuty:P0}",
            $"{axisEndTime:HH:mm:ss}");
    }

    private static string FormatDurationDelta(int deltaSeconds)
    {
        if (deltaSeconds == 0)
        {
            return "不变";
        }

        return deltaSeconds < 0 ? $"提前 {Math.Abs(deltaSeconds)}s" : $"延后 {deltaSeconds}s";
    }

    private static string FormatSignedNumber(double delta)
    {
        if (Math.Abs(delta) < 0.005)
        {
            return "0";
        }

        return delta > 0 ? $"+{delta:0.##}" : $"{delta:0.##}";
    }

    private IReadOnlyList<SimulationInletCardViewModel> BuildAirInletCards(EnvironmentControlTickResult tick)
    {
        var cycle = tick.CurrentCycle;
        if (cycle is null)
        {
            return [];
        }

        var inletCommands = cycle.Commands
            .Where(item => item.EquipmentType == ControlledEquipmentType.AirInlet)
            .GroupBy(item => item.EquipmentId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderBy(item => item.Timestamp).Last())
            .OrderBy(item => item.EquipmentId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (inletCommands.Count == 0)
        {
            return
            [
                new SimulationInletCardViewModel(
                    "AirInlet.Main",
                    cycle.AirInletOpeningPercent > 0 ? "开启" : "关闭",
                    $"{cycle.AirInletOpeningPercent:0.##}%",
                    $"{cycle.StartTime:HH:mm:ss}-{cycle.EndTime:HH:mm:ss}",
                    cycle.AirInletOpeningPercent > 0 ? "#E5F4F8" : "#F3F0EA",
                    cycle.AirInletOpeningPercent > 0 ? "#5BA7C2" : "#C9C0B3")
            ];
        }

        return inletCommands
            .Select(command =>
            {
                var opening = command.Value ?? cycle.AirInletOpeningPercent;
                var isOpen = opening > 0;
                return new SimulationInletCardViewModel(
                    command.EquipmentId,
                    isOpen ? "开启" : "关闭",
                    $"{opening:0.##}%",
                    $"{command.Timestamp:HH:mm:ss.fff} 调整",
                    isOpen ? "#E5F4F8" : "#F3F0EA",
                    isOpen ? "#5BA7C2" : "#C9C0B3");
            })
            .ToList();
    }

    private IReadOnlyList<SimulationFanZoneViewModel> BuildFanZones(EnvironmentControlTickResult tick)
    {
        var cycle = tick.CurrentCycle;
        if (cycle is null)
        {
            return [];
        }

        var selectedFixed = ResolveSelectedFixedFans(cycle);
        var selectedVariable = ResolveSelectedVariableFans(cycle);
        var activeFixed = ResolveActiveEquipmentIds(cycle.Commands, tick.Timestamp, ControlledEquipmentType.FixedFanGroup);
        var activeVariable = ResolveActiveEquipmentIds(cycle.Commands, tick.Timestamp, ControlledEquipmentType.VariableFanGroup);

        var sustainFans = CreateFixedFanCards(
            selectedFixed.TryGetValue(FanOperationMode.Sustain, out var sustain) ? sustain : [],
            activeFixed,
            "整周期常开");
        var alternateFans = CreateFixedFanCards(
            selectedFixed.TryGetValue(FanOperationMode.Alternately, out var alternate) ? alternate : [],
            activeFixed,
            $"交替运行 {cycle.AlternateRunCount} 台");
        var circulateFans = CreateFixedFanCards(
            selectedFixed.TryGetValue(FanOperationMode.Circulate, out var circulate) ? circulate : [],
            activeFixed,
            $"按开窗周期参与，当前档最短开机 {ResolveMinimumOpenDuration(cycle)}s");
        var variableFans = CreateVariableFanCards(selectedVariable, activeVariable, cycle);

        var closedFans = CreateClosedFanCards(
            selectedFixed.TryGetValue(FanOperationMode.Closed, out var closed) ? closed : []);

        return
        [
            new SimulationFanZoneViewModel("常开区", "定频风机整周期持续运行", sustainFans),
            new SimulationFanZoneViewModel("交替区", "按交替槽位轮换投入", alternateFans),
            new SimulationFanZoneViewModel("循环区", "按当前周期开机时长参与", circulateFans),
            new SimulationFanZoneViewModel("变频区", "展示变频风机实时频率", variableFans),
            new SimulationFanZoneViewModel("关闭区", "档位配置里标记为 Closed 的风机组", closedFans)
        ];
    }

    private Dictionary<FanOperationMode, IReadOnlyList<string>> ResolveSelectedFixedFans(EnvironmentControlCycle cycle)
    {
        if (cycle.Mode == VentilationMode.TransitionalVentilation)
        {
            var level = _configuration.Ventilation.TransitionalLevels.FirstOrDefault(item =>
                string.Equals(item.LevelName, cycle.Level, StringComparison.OrdinalIgnoreCase));
            if (level is null)
            {
                return [];
            }

            return level.FanUnitList
                .Where(item => !string.IsNullOrWhiteSpace(item.Name))
                .GroupBy(item => item.OperationMode ?? FanOperationMode.Unknown)
                .ToDictionary(
                    group => group.Key,
                    group => (IReadOnlyList<string>)group
                        .Select(item => NormalizeEquipmentName(item.Name))
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                        .ToList());
        }

        var longitudinalLevel = _configuration.Ventilation.LongitudinalLevels.FirstOrDefault(item =>
            string.Equals(item.LevelName, cycle.Level, StringComparison.OrdinalIgnoreCase));
        if (longitudinalLevel is null)
        {
            return [];
        }

        return new Dictionary<FanOperationMode, IReadOnlyList<string>>
        {
            [FanOperationMode.Sustain] = longitudinalLevel.VenFanUnitList
                .Select(item => item.Name)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(NormalizeEquipmentName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };
    }

    private IReadOnlyList<string> ResolveSelectedVariableFans(EnvironmentControlCycle cycle)
    {
        IEnumerable<string?> names = cycle.Mode == VentilationMode.TransitionalVentilation
            ? _configuration.Ventilation.TransitionalLevels
                .FirstOrDefault(item => string.Equals(item.LevelName, cycle.Level, StringComparison.OrdinalIgnoreCase))
                ?.VariableFanUnitList
                .Select(item => item.Name ?? item.ModelName)
                ?? []
            : _configuration.Ventilation.LongitudinalLevels
                .FirstOrDefault(item => string.Equals(item.LevelName, cycle.Level, StringComparison.OrdinalIgnoreCase))
                ?.VariableFanUnitList
                .Select(item => item.Name ?? item.ModelName)
                ?? [];

        var resolved = names
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return resolved.Count == 0
            ? _variableFanCatalog
            : resolved;
    }

    private IReadOnlyList<SimulationEquipmentCardViewModel> CreateFixedFanCards(
        IReadOnlyList<string> equipmentIds,
        IReadOnlySet<string> activeEquipmentIds,
        string detail)
    {
        return equipmentIds
            .Select(name =>
            {
                var isActive = activeEquipmentIds.Contains(name);
                return new SimulationEquipmentCardViewModel(
                    name,
                    isActive ? "运行" : "待命",
                    isActive ? "100%" : "0%",
                    detail,
                    isActive ? "#E7F4EC" : "#F4F1EB",
                    isActive ? "#4D8F64" : "#C9C0B3");
            })
            .ToList();
    }

    private static IReadOnlyList<SimulationEquipmentCardViewModel> CreateClosedFanCards(
        IReadOnlyList<string> equipmentIds)
    {
        return equipmentIds
            .Select(name => new SimulationEquipmentCardViewModel(
                name,
                "关闭",
                "Closed",
                "档位配置标记为 Closed",
                "#F2EFEB",
                "#C9C0B3"))
            .ToList();
    }

    private static IReadOnlyList<SimulationEquipmentCardViewModel> CreateVariableFanCards(
        IReadOnlyList<string> equipmentIds,
        IReadOnlySet<string> activeEquipmentIds,
        EnvironmentControlCycle cycle)
    {
        return equipmentIds
            .Select(name =>
            {
                var isActive = activeEquipmentIds.Contains(name) || cycle.VariableFanFrequency > 0;
                return new SimulationEquipmentCardViewModel(
                    name,
                    isActive ? "运行" : "待机",
                    isActive ? $"{cycle.VariableFanFrequency} Hz" : "0 Hz",
                    $"计划风量 {cycle.PlannedAirVolume:0.##}",
                    isActive ? "#F9E9E2" : "#F4F1EB",
                    isActive ? "#C66D43" : "#C9C0B3");
            })
            .ToList();
    }

    private static HashSet<string> ResolveActiveEquipmentIds(
        IReadOnlyList<ControlCommand> commands,
        DateTimeOffset timestamp,
        ControlledEquipmentType equipmentType)
    {
        return commands
            .Where(item => item.EquipmentType == equipmentType && item.Timestamp <= timestamp)
            .GroupBy(item => NormalizeEquipmentName(item.EquipmentId), StringComparer.OrdinalIgnoreCase)
            .Where(group =>
            {
                var latest = group.OrderBy(item => item.Timestamp).Last();
                return latest.CommandType switch
                {
                    ControlCommandType.TurnOn => true,
                    ControlCommandType.SetFrequency => (latest.Value ?? 0d) > 0,
                    ControlCommandType.SetOpening => (latest.Value ?? 0d) > 0,
                    _ => false
                };
            })
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string NormalizeEquipmentName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? string.Empty : name.Trim();

    private static string FormatCycleAdjustment(EnvironmentControlCycle cycle) =>
        cycle.WasAdjustedInCycle
            ? cycle.InCycleAdjustmentSummary ?? "已调整"
            : "未调整";

    private int ResolveMinimumOpenDuration(EnvironmentControlCycle cycle)
    {
        if (cycle.Mode != VentilationMode.TransitionalVentilation)
        {
            return cycle.FanOpenDurationSeconds;
        }

        return _configuration.Ventilation.TransitionalLevels
            .FirstOrDefault(item => string.Equals(item.LevelName, cycle.Level, StringComparison.OrdinalIgnoreCase))
            ?.MinOpenDuration ?? cycle.FanOpenDurationSeconds;
    }

    private void RefreshInstructionLog()
    {
        Replace(InstructionEquipmentFilters, BuildInstructionEquipmentFilters(_session.DispatchedCommands));
        if (!InstructionEquipmentFilters.Any(item => string.Equals(item.Key, _selectedInstructionEquipment.Key, StringComparison.Ordinal)))
        {
            _selectedInstructionEquipment = InstructionEquipmentFilters[0];
            OnPropertyChanged(nameof(SelectedInstructionEquipment));
        }

        Replace(InstructionRows, BuildInstructionRows(_session.DispatchedCommands, _selectedInstructionEquipment.Key));
    }

    private static IReadOnlyList<SimulationInstructionEquipmentFilter> BuildInstructionEquipmentFilters(IReadOnlyList<ControlCommand> commands)
    {
        var filters = new List<SimulationInstructionEquipmentFilter>
        {
            SimulationInstructionEquipmentFilter.CreateAll()
        };

        filters.AddRange(commands
            .Select(command => new SimulationInstructionEquipmentFilter(
                Key: FormatEquipmentFilterKey(command),
                Title: FormatEquipmentDisplay(command)))
            .DistinctBy(item => item.Key)
            .OrderBy(item => item.Title, StringComparer.OrdinalIgnoreCase));

        return filters;
    }

    private static IReadOnlyList<SimulationInstructionLogRowViewModel> BuildInstructionRows(
        IReadOnlyList<ControlCommand> commands,
        string selectedFilter)
    {
        var filteredCommands = commands
            .Where(command => MatchesInstructionFilter(command, selectedFilter))
            .OrderByDescending(item => item.Timestamp)
            .ThenByDescending(item => item.CycleSequence)
            .Take(60)
            .ToList();

        var rows = new List<SimulationInstructionLogRowViewModel>(filteredCommands.Count + 8);
        var latest = filteredCommands.FirstOrDefault();

        foreach (var cycleGroup in filteredCommands.GroupBy(BuildCycleGroupKey))
        {
            rows.Add(new SimulationInstructionGroupRowViewModel(
                cycleGroup.First().CycleSequence > 0 ? $"周期 #{cycleGroup.First().CycleSequence}" : "未归属周期",
                $"{cycleGroup.Count()} 条指令"));

            foreach (var command in cycleGroup)
            {
                var isLatest = ReferenceEquals(command, latest);
                rows.Add(new SimulationInstructionEntryRowViewModel(
                    command.Timestamp.ToString("HH:mm:ss.fff"),
                    FormatEquipmentDisplay(command),
                    FormatCommandAction(command),
                    FormatCommandValue(command),
                    command.CycleSequence > 0 ? $"#{command.CycleSequence}" : "-",
                    command.Reason ?? "-",
                    isLatest,
                    isLatest ? "#FFF4CC" : "#FFFFFFFF"));
            }
        }

        return rows;
    }

    private static StepLineSeries<DateTimePoint> BuildStepSeries(string name, IReadOnlyList<DateTimePoint> values, SKColor color) =>
        new()
        {
            Name = name,
            Values = values,
            GeometrySize = 0,
            Fill = null,
            Stroke = new SolidColorPaint(color, 3f),
            XToolTipLabelFormatter = point => FormatTooltipTime(point),
            YToolTipLabelFormatter = point => $"{name} {point.Coordinate.PrimaryValue:0.##}",
            AnimationsSpeed = TimeSpan.Zero
        };

    private static ScatterSeries<DateTimePoint> BuildScatterSeries(string name, IReadOnlyList<DateTimePoint> values, SKColor color) =>
        new()
        {
            Name = name,
            Values = values,
            GeometrySize = 12,
            Fill = new SolidColorPaint(color),
            Stroke = null,
            XToolTipLabelFormatter = point => FormatTooltipTime(point),
            YToolTipLabelFormatter = point => $"{name} {point.Coordinate.PrimaryValue:0.##}",
            AnimationsSpeed = TimeSpan.Zero
        };

    private void DispatchInstructionsUpTo(DateTimeOffset targetTime)
    {
        var dueCommands = _engine.AdvanceExecution(_session, targetTime);
        if (dueCommands.Count == 0)
        {
            return;
        }

        RefreshInstructionLog();
    }

    private void ResetExecutionAnchor(DateTimeOffset utcNow)
    {
        _executionClockTime ??= _session.LastTickResult?.Timestamp ?? _session.Options.StartTime;
        _executionAnchorUtc = utcNow;
        _executionAnchorTime = _executionClockTime;
    }

    private void ClearExecutionAnchor()
    {
        _executionAnchorUtc = null;
        _executionAnchorTime = null;
    }

    private static string FormatEquipmentDisplay(ControlCommand command) =>
        string.IsNullOrWhiteSpace(command.EquipmentId)
            ? command.EquipmentType.ToString()
            : $"{FormatEquipmentType(command.EquipmentType)} / {command.EquipmentId}";

    private static string FormatEquipmentFilterKey(ControlCommand command) =>
        $"{(int)command.EquipmentType}:{command.EquipmentId}";

    private static bool MatchesInstructionFilter(ControlCommand command, string selectedFilter) =>
        string.IsNullOrWhiteSpace(selectedFilter)
        || string.Equals(selectedFilter, SimulationInstructionEquipmentFilter.AllKey, StringComparison.Ordinal)
        || string.Equals(selectedFilter, FormatEquipmentFilterKey(command), StringComparison.Ordinal);

    private static string BuildCycleGroupKey(ControlCommand command) =>
        command.CycleSequence > 0 ? $"Cycle:{command.CycleSequence}" : $"None:{command.Timestamp:yyyyMMddHHmmssfff}";

    private static string FormatEquipmentType(ControlledEquipmentType equipmentType) =>
        equipmentType switch
        {
            ControlledEquipmentType.AirInlet => "进风口",
            ControlledEquipmentType.FixedFanGroup => "定速风机",
            ControlledEquipmentType.VariableFanGroup => "变频风机",
            ControlledEquipmentType.StirringFanGroup => "搅拌风机",
            _ => equipmentType.ToString()
        };

    private static string FormatCommandAction(ControlCommand command) =>
        command.CommandType switch
        {
            ControlCommandType.TurnOn => "开启",
            ControlCommandType.TurnOff => "关闭",
            ControlCommandType.SetFrequency => "设置频率",
            ControlCommandType.SetOpening => "设置开度",
            _ => command.CommandType.ToString()
        };

    private static string FormatCommandValue(ControlCommand command)
    {
        if (command.Value is null)
        {
            return "-";
        }

        return string.IsNullOrWhiteSpace(command.Unit)
            ? command.Value.Value.ToString("0.##", CultureInfo.InvariantCulture)
            : $"{command.Value.Value.ToString("0.##", CultureInfo.InvariantCulture)} {command.Unit}";
    }

    private static string FormatCommandLabel(ControlCommand command) =>
        $"{FormatEquipmentDisplay(command)} {FormatCommandAction(command)} {FormatCommandValue(command)}".TrimEnd();

    private IReadOnlyList<ISeries> BuildDetailedActionSeries(IReadOnlyList<ControlCommand> commands)
    {
        _actionAxis.MaxLimit = 5.5;

        var sortedCommands = commands
            .OrderBy(item => item.Timestamp)
            .ThenBy(item => item.EquipmentType)
            .ThenBy(item => item.EquipmentId, StringComparer.Ordinal)
            .ToList();
        var openingState = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        var variableFrequency = new List<DateTimePoint>();
        var fixedFanOn = new List<DateTimePoint>();
        var fixedFanOff = new List<DateTimePoint>();
        var airInletOpening = new List<DateTimePoint>();
        var airInletClosing = new List<DateTimePoint>();

        foreach (var command in sortedCommands)
        {
            switch (command.EquipmentType)
            {
                case ControlledEquipmentType.VariableFanGroup:
                    variableFrequency.Add(new DateTimePoint(command.Timestamp.LocalDateTime, 1));
                    break;

                case ControlledEquipmentType.FixedFanGroup when command.CommandType == ControlCommandType.TurnOn:
                    fixedFanOn.Add(new DateTimePoint(command.Timestamp.LocalDateTime, 2));
                    break;

                case ControlledEquipmentType.FixedFanGroup when command.CommandType == ControlCommandType.TurnOff:
                    fixedFanOff.Add(new DateTimePoint(command.Timestamp.LocalDateTime, 3));
                    break;

                case ControlledEquipmentType.AirInlet when command.CommandType == ControlCommandType.SetOpening:
                {
                    var targetOpening = command.Value ?? 0;
                    var previousOpening = openingState.TryGetValue(command.EquipmentId, out var knownOpening)
                        ? knownOpening
                        : 0;

                    if (targetOpening >= previousOpening)
                    {
                        airInletOpening.Add(new DateTimePoint(command.Timestamp.LocalDateTime, 4));
                    }
                    else
                    {
                        airInletClosing.Add(new DateTimePoint(command.Timestamp.LocalDateTime, 5));
                    }

                    openingState[command.EquipmentId] = targetOpening;
                    break;
                }
            }
        }

        return
        [
            BuildScatterSeries("变频调频", variableFrequency, new SKColor(0x7D, 0x3C, 0x98)),
            BuildScatterSeries("定速风机开", fixedFanOn, new SKColor(0x1F, 0x7A, 0x5A)),
            BuildScatterSeries("定速风机关", fixedFanOff, new SKColor(0xC0, 0x39, 0x2B)),
            BuildScatterSeries("风窗开大", airInletOpening, new SKColor(0x2E, 0x86, 0xC1)),
            BuildScatterSeries("风窗关小", airInletClosing, new SKColor(0xD6, 0x89, 0x10))
        ];
    }

    private static string FormatActionDisplay(double value) =>
        value switch
        {
            >= 0.5 and < 1.5 => "变频调频",
            >= 1.5 and < 2.5 => "定速开",
            >= 2.5 and < 3.5 => "定速关",
            >= 3.5 and < 4.5 => "风窗开大",
            >= 4.5 and < 5.5 => "风窗关小",
            _ => string.Empty
        };

    private static List<DateTimePoint> BuildStepPoints<T>(
        IReadOnlyList<T> segments,
        Func<T, DateTimeOffset> startSelector,
        Func<T, DateTimeOffset> endSelector,
        Func<T, double> valueSelector)
    {
        var result = new List<DateTimePoint>();
        foreach (var segment in segments)
        {
            var start = startSelector(segment).LocalDateTime;
            var end = endSelector(segment).LocalDateTime;
            var value = valueSelector(segment);

            result.Add(new DateTimePoint(start, value));
            result.Add(new DateTimePoint(end, value));
        }

        return result;
    }

    private static List<DateTimePoint> BuildStepPoints(
        IReadOnlyList<EnvironmentControlCycle> cycles,
        Func<EnvironmentControlCycle, double> valueSelector) =>
        BuildStepPoints(cycles, item => item.StartTime, item => item.EndTime, valueSelector);

    private static double ModeToCode(VentilationMode mode) =>
        mode switch
        {
            VentilationMode.MiniVentilation => 1,
            VentilationMode.TransitionalVentilation => 2,
            VentilationMode.LongitudinalVentilation => 3,
            _ => 0
        };

    private int LevelToCode(string? level)
    {
        if (string.IsNullOrWhiteSpace(level))
        {
            return 0;
        }

        return _levelCodeMap.TryGetValue(level, out var code) ? code : 0;
    }

    private static double SortLevelToken(string? level)
    {
        if (string.IsNullOrWhiteSpace(level))
        {
            return double.MaxValue;
        }

        var digits = new string(level.Where(char.IsDigit).ToArray());
        return double.TryParse(digits, out var number)
            ? number
            : double.MaxValue - 1;
    }

    private static string FormatModeCode(double value) =>
        value switch
        {
            >= 0.5 and < 1.5 => "最小",
            >= 1.5 and < 2.5 => "过渡",
            >= 2.5 and < 3.5 => "纵向",
            _ => string.Empty
        };

    private string FormatLevelCode(double value)
    {
        var rounded = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        if (rounded <= 0)
        {
            return string.Empty;
        }

        return _levelCodeMap.FirstOrDefault(item => item.Value == rounded).Key ?? string.Empty;
    }

    private static string FormatActionCode(double value) =>
        value switch
        {
            >= 0.5 and < 1.5 => "变频风机",
            >= 1.5 and < 2.5 => "定速风机",
            >= 2.5 and < 3.5 => "风窗",
            _ => string.Empty
        };

    private void RaiseSessionFlags()
    {
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsStopped));
    }

    private static string FormatModeName(VentilationMode mode) =>
        mode switch
        {
            VentilationMode.MiniVentilation => "最小",
            VentilationMode.TransitionalVentilation => "过渡",
            VentilationMode.LongitudinalVentilation => "纵向",
            _ => mode.ToString()
        };

    private static string FormatExecutionPhase(VentilationExecutionPhase phase) =>
        phase switch
        {
            VentilationExecutionPhase.Holding => "保持",
            VentilationExecutionPhase.Upgrading => "增风",
            VentilationExecutionPhase.Downgrading => "减风",
            VentilationExecutionPhase.Stabilizing => "稳定",
            _ => phase.ToString()
        };

    private static string DescribeTransitionDelay(EnvironmentControlTickResult tick)
    {
        if (tick.DesiredMode == tick.Mode && string.Equals(tick.RequestedLevel, tick.Level, StringComparison.Ordinal))
        {
            return "无";
        }

        return tick.DesiredMode != tick.Mode
            ? $"跨模式延时：{FormatModeName(tick.DesiredMode)} -> {FormatModeName(tick.Mode)}"
            : $"档位延时：{tick.RequestedLevel ?? "-"} -> {tick.Level ?? "-"}";
    }

    private static string FormatNumber(double? value) => value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-";

    private void UpdateTimelineBounds(
        IReadOnlyList<EnvironmentControlTickResult> history,
        IReadOnlyList<EnvironmentControlCycle> cycles,
        IReadOnlyList<ControlCommand> commands,
        DateTimeOffset now)
    {
        var allTicks = history.Select(item => item.Timestamp.Ticks)
            .Concat(cycles.Select(item => item.StartTime.Ticks))
            .Concat(cycles.Select(item => item.EndTime.Ticks))
            .Concat(commands.Select(item => item.Timestamp.Ticks))
            .DefaultIfEmpty(now.Ticks)
            .OrderBy(item => item)
            .ToList();

        _timelineDataMinTicks = allTicks[0];
        _timelineDataMaxTicks = allTicks[^1];
    }

    private void ClampViewport(ref long minTicks, ref long maxTicks, long range)
    {
        if (_timelineDataMinTicks is null || _timelineDataMaxTicks is null)
        {
            return;
        }

        var padding = TimeSpan.FromMinutes(1).Ticks;
        var allowedMin = _timelineDataMinTicks.Value - padding;
        var allowedMax = Math.Max(_timelineDataMaxTicks.Value + padding, allowedMin + range);

        if (minTicks < allowedMin)
        {
            minTicks = allowedMin;
            maxTicks = minTicks + range;
        }

        if (maxTicks > allowedMax)
        {
            maxTicks = allowedMax;
            minTicks = maxTicks - range;
        }
    }

    private static IReadOnlyList<string> BuildTimelineTickLabels(DateTime start, DateTime end)
    {
        if (end <= start)
        {
            return ["", "", "", "", "", "", ""];
        }

        var totalTicks = end.Ticks - start.Ticks;
        return Enumerable.Range(0, 7)
            .Select(index =>
            {
                var ratio = index / 6d;
                var tick = start.Ticks + (long)(totalTicks * ratio);
                return new DateTime(tick).ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            })
            .ToArray();
    }

    private static string FormatTooltipTime(ChartPoint point)
    {
        var ticks = (long)point.Coordinate.SecondaryValue;
        return new DateTime(ticks).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private void UpdateEnvironmentStatus(EnvironmentControlTickResult? tick, DateTimeOffset now)
    {
        var input = tick?.InputFrame ?? _session.InputSource.CreateInputFrame(now);
        EnvironmentSnapshotSummary =
            $"当前环境：舍内 {FormatNumber(input.IndoorAvgTemp)} °C | 室外 {FormatNumber(input.OutdoorTemp)} °C | 湿度 {FormatNumber(input.Humidity)} % | 负压 {FormatNumber(input.Pressure)} Pa";

        var elapsedMinutes = Math.Max(0, (now - _session.InputSource.AnchorTime).TotalMinutes);
        var driftItems = BuildDriftEffectItems(input);
        DriftStatusSummary = driftItems.Count == 0
            ? $"动态漂移未生效：当前按基线输入运行，锚点时间 {_session.InputSource.AnchorTime:HH:mm:ss}。"
            : $"动态漂移已生效：距锚点 {elapsedMinutes:0.#} 分钟，{string.Join(" | ", driftItems)}";
    }

    private IReadOnlyList<string> BuildDriftEffectItems(EnvironmentControlInputFrame input)
    {
        var scenario = _session.InputSource.Scenario;
        var items = new List<string>();

        AppendDrift(items, "舍内", scenario.IndoorAverageTemperature, input.IndoorAvgTemp);
        AppendDrift(items, "室外", scenario.OutdoorTemperature, input.OutdoorTemp);
        AppendDrift(items, "湿度", scenario.IndoorHumidity, input.Humidity);
        AppendDrift(items, "CO2", scenario.CO2, input.CO2);
        AppendDrift(items, "NH3", scenario.NH3, input.NH3);
        AppendDrift(items, "风速", scenario.WindSpeed, input.WindSpeed);
        AppendDrift(items, "负压", scenario.Pressure, input.Pressure);

        return items;
    }

    private static void AppendDrift(ICollection<string> target, string label, double? baseline, double? current)
    {
        if (baseline is null || current is null)
        {
            return;
        }

        var delta = current.Value - baseline.Value;
        if (Math.Abs(delta) < 0.01)
        {
            return;
        }

        target.Add($"{label} {delta:+0.##;-0.##;0}");
    }

    private static void AppendDrift(ICollection<string> target, string label, int? baseline, int? current)
    {
        if (baseline is null || current is null)
        {
            return;
        }

        var delta = current.Value - baseline.Value;
        if (delta == 0)
        {
            return;
        }

        target.Add($"{label} {delta:+#;-#;0}");
    }

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> values)
    {
        target.Clear();
        foreach (var value in values)
        {
            target.Add(value);
        }
    }

    private void RaiseViewportChanged()
    {
        OnPropertyChanged(nameof(TimelineViewStartLocal));
        OnPropertyChanged(nameof(TimelineViewEndLocal));
    }

    private sealed record SimulationSections(
        IReadOnlyList<RectangularSection> WithCycles,
        IReadOnlyList<RectangularSection> CurrentOnly);

    private static IReadOnlyList<SimulationQuickScenarioOption> BuildQuickScenarios() =>
    [
        new SimulationQuickScenarioOption(
            "default",
            "默认稳态",
            "适合作为人工微调起点，先看基础控制节奏。",
            configuration => EnvironmentControlScenarioFactory.CreateDefault(configuration),
            "steady"),
        new SimulationQuickScenarioOption(
            "morning-warmup",
            "清晨升温",
            "夜间结束后舍温偏低，观察从保温向过渡通风的恢复。",
            configuration =>
            {
                return CloneScenario(
                    EnvironmentControlScenarioFactory.CreateDefault(configuration),
                    isDaytime: true,
                    heatingActive: true,
                    outdoorTemperature: 12,
                    indoorAverageTemperature: 22.5,
                    indoorHumidity: 72,
                    co2: 1600,
                    pressure: 8);
            },
            "warming"),
        new SimulationQuickScenarioOption(
            "hot-humid",
            "午后高温高湿",
            "适合看过渡风量拉升、除湿条件和纵向切换窗口。",
            configuration =>
            {
                return CloneScenario(
                    EnvironmentControlScenarioFactory.CreateDefault(configuration),
                    isDaytime: true,
                    outdoorTemperature: 33,
                    indoorAverageTemperature: 35,
                    indoorHumidity: 86,
                    co2: 1200,
                    nh3: 8,
                    windSpeed: 1.8,
                    pressure: 18,
                    wetCurtainActive: true);
            },
            "heat-rise"),
        new SimulationQuickScenarioOption(
            "dehumidify",
            "高湿待除湿",
            "湿度高但温度不算极端，便于单看除湿增风。",
            configuration =>
            {
                return CloneScenario(
                    EnvironmentControlScenarioFactory.CreateDefault(configuration),
                    isDaytime: false,
                    outdoorTemperature: 18,
                    indoorAverageTemperature: 26,
                    indoorHumidity: 92,
                    co2: 900,
                    nh3: 4,
                    pressure: 12,
                    allowDehumidification: true,
                    wetCurtainActive: false,
                    heatingActive: false);
            },
            "humid-build"),
        new SimulationQuickScenarioOption(
            "co2-high",
            "CO2 快速累积",
            "看气体规则是否优先增风，以及与当前模式的叠加效果。",
            configuration =>
            {
                return CloneScenario(
                    EnvironmentControlScenarioFactory.CreateDefault(configuration),
                    isDaytime: false,
                    outdoorTemperature: 16,
                    indoorAverageTemperature: 25.5,
                    indoorHumidity: 74,
                    co2: 3200,
                    nh3: 5,
                    pressure: 10,
                    allowLongitudinalVentilation: false);
            },
            "gas-build"),
        new SimulationQuickScenarioOption(
            "nh3-high",
            "NH3 排氨",
            "适合验证氨气超限时的提风动作和事件流。",
            configuration =>
            {
                return CloneScenario(
                    EnvironmentControlScenarioFactory.CreateDefault(configuration),
                    isDaytime: true,
                    outdoorTemperature: 21,
                    indoorAverageTemperature: 27,
                    indoorHumidity: 70,
                    co2: 1100,
                    nh3: 28,
                    windSpeed: 1.2,
                    pressure: 14);
            },
            "gas-build"),
        new SimulationQuickScenarioOption(
            "night-keep-warm",
            "夜间保温",
            "观察低温、禁纵向、加热开启时的小通风保持。",
            configuration =>
            {
                return CloneScenario(
                    EnvironmentControlScenarioFactory.CreateDefault(configuration),
                    isDaytime: false,
                    outdoorTemperature: 6,
                    indoorAverageTemperature: 21,
                    indoorHumidity: 68,
                    co2: 1500,
                    nh3: 3,
                    pressure: 6,
                    heatingActive: true,
                    allowLongitudinalVentilation: false);
            },
            "steady"),
        new SimulationQuickScenarioOption(
            "longitudinal-window",
            "纵向切换窗口",
            "室内外温度和风速都接近纵向门槛，适合调试切换边界。",
            configuration =>
            {
                return CloneScenario(
                    EnvironmentControlScenarioFactory.CreateDefault(configuration),
                    isDaytime: true,
                    outdoorTemperature: 28,
                    indoorAverageTemperature: 31,
                    indoorHumidity: 66,
                    co2: 900,
                    nh3: 2,
                    windSpeed: 2.8,
                    pressure: 20,
                    allowLongitudinalVentilation: true);
            },
            "heat-rise"),
        new SimulationQuickScenarioOption(
            "in-cycle-upgrade",
            "周期内调升",
            "先以较低过渡档运行，风机停下后在同周期内突增需求，便于观察当前周期被提前结束。",
            configuration =>
            {
                return CloneScenario(
                    EnvironmentControlScenarioFactory.CreateDefault(configuration),
                    isDaytime: true,
                    outdoorTemperature: 22,
                    indoorAverageTemperature: 27.1,
                    indoorHumidity: 74,
                    co2: 980,
                    nh3: 3,
                    pressure: 10,
                    allowLongitudinalVentilation: false,
                    wetCurtainActive: false,
                    heatingActive: false);
            },
            "in-cycle-up"),
        new SimulationQuickScenarioOption(
            "in-cycle-downgrade",
            "周期内调降",
            "已验证可触发：先缓慢升温爬升到下一周期，再在周期内突降需求，便于观察开机时长和周期结束时间被改写。",
            configuration =>
            {
                return CloneScenario(
                    EnvironmentControlScenarioFactory.CreateDefault(configuration),
                    isDaytime: true,
                    outdoorTemperature: 22,
                    indoorAverageTemperature: 23,
                    indoorHumidity: 70,
                    co2: 500,
                    nh3: 0,
                    pressure: 10,
                    allowLongitudinalVentilation: false,
                    wetCurtainActive: false,
                    heatingActive: false);
            },
            "in-cycle-down")
    ];

    private static EnvironmentControlScenario CloneScenario(
        EnvironmentControlScenario source,
        int? overrideDayAge = null,
        int? overrideCurrentQuantity = null,
        double? outdoorTemperature = null,
        double? indoorAverageTemperature = null,
        double? indoorHumidity = null,
        int? co2 = null,
        int? nh3 = null,
        double? windSpeed = null,
        double? pressure = null,
        bool? isDaytime = null,
        bool? heatingActive = null,
        bool? allowDehumidification = null,
        bool? allowLongitudinalVentilation = null,
        bool? wetCurtainActive = null) =>
        new()
        {
            BatchStartTime = source.BatchStartTime,
            OverrideDayAge = overrideDayAge ?? source.OverrideDayAge,
            OverrideCurrentQuantity = overrideCurrentQuantity ?? source.OverrideCurrentQuantity,
            OutdoorTemperature = outdoorTemperature ?? source.OutdoorTemperature,
            IndoorAverageTemperature = indoorAverageTemperature ?? source.IndoorAverageTemperature,
            IndoorHumidity = indoorHumidity ?? source.IndoorHumidity,
            CO2 = co2 ?? source.CO2,
            NH3 = nh3 ?? source.NH3,
            WindSpeed = windSpeed ?? source.WindSpeed,
            Pressure = pressure ?? source.Pressure,
            IsDaytime = isDaytime ?? source.IsDaytime,
            HeatingActive = heatingActive ?? source.HeatingActive,
            AllowDehumidification = allowDehumidification ?? source.AllowDehumidification,
            AllowLongitudinalVentilation = allowLongitudinalVentilation ?? source.AllowLongitudinalVentilation,
            WetCurtainActive = wetCurtainActive ?? source.WetCurtainActive
        };

    private static IReadOnlyList<SimulationSignalPresetOption> BuildSignalPresets() =>
    [
        new SimulationSignalPresetOption(
            "steady",
            "稳定",
            "环境基本不漂移，适合观察纯控制响应。",
            input => input.Load(new EnvironmentSimulationSignalProfile())),
        new SimulationSignalPresetOption(
            "warming",
            "缓慢回温",
            "室外与舍内温度缓慢上升。",
            input => input.Load(new EnvironmentSimulationSignalProfile
            {
                OutdoorTemperatureRatePerMinute = 0.08,
                IndoorTemperatureRatePerMinute = 0.12,
                HumidityRatePerMinute = -0.2
            })),
        new SimulationSignalPresetOption(
            "heat-rise",
            "持续升温",
            "午后热压持续增强。",
            input => input.Load(new EnvironmentSimulationSignalProfile
            {
                OutdoorTemperatureRatePerMinute = 0.18,
                IndoorTemperatureRatePerMinute = 0.22,
                HumidityRatePerMinute = 0.25,
                PressureRatePerMinute = 0.1
            })),
        new SimulationSignalPresetOption(
            "humid-build",
            "湿度累积",
            "湿度逐步抬升，方便看除湿触发。",
            input => input.Load(new EnvironmentSimulationSignalProfile
            {
                IndoorTemperatureRatePerMinute = 0.03,
                HumidityRatePerMinute = 0.45,
                CO2RatePerMinute = 8
            })),
        new SimulationSignalPresetOption(
            "gas-build",
            "气体累积",
            "CO2/NH3 持续积累，适合看气体增风。",
            input => input.Load(new EnvironmentSimulationSignalProfile
            {
                CO2RatePerMinute = 60,
                NH3RatePerMinute = 0.6,
                HumidityRatePerMinute = 0.1
            })),
        new SimulationSignalPresetOption(
            "in-cycle-up",
            "周期内抬升",
            "在风机已停后的同一周期内突增温度/湿度/CO2，触发提前结束当前周期。",
            input => input.Load(new EnvironmentSimulationSignalProfile
            {
                StepAfterSeconds = 65,
                IndoorTemperatureStepDelta = 4.2,
                HumidityStepDelta = 8,
                CO2StepDelta = 1800,
                PressureStepDelta = 4
            })),
        new SimulationSignalPresetOption(
            "in-cycle-down",
            "周期内回落",
            "已验证可触发：先按 1.8°C/min 升温，100s 时再突降，第二个周期内会出现开机段和周期结束时间调整。",
            input => input.Load(new EnvironmentSimulationSignalProfile
            {
                IndoorTemperatureRatePerMinute = 1.8,
                StepAfterSeconds = 100,
                IndoorTemperatureStepDelta = -3.5,
                HumidityStepDelta = -7,
                CO2StepDelta = -1050,
                PressureStepDelta = -3
            }))
    ];
}

public sealed class SimulationSignalInputViewModel : ViewModelBase
{
    private double _outdoorTemperatureRatePerMinute;
    private double _indoorTemperatureRatePerMinute;
    private double _humidityRatePerMinute;
    private double _co2RatePerMinute;
    private double _nh3RatePerMinute;
    private double _windSpeedRatePerMinute;
    private double _pressureRatePerMinute;
    private int? _stepAfterSeconds;
    private double _outdoorTemperatureStepDelta;
    private double _indoorTemperatureStepDelta;
    private double _humidityStepDelta;
    private double _co2StepDelta;
    private double _nh3StepDelta;
    private double _windSpeedStepDelta;
    private double _pressureStepDelta;

    public double OutdoorTemperatureRatePerMinute { get => _outdoorTemperatureRatePerMinute; set => SetProperty(ref _outdoorTemperatureRatePerMinute, value); }
    public double IndoorTemperatureRatePerMinute { get => _indoorTemperatureRatePerMinute; set => SetProperty(ref _indoorTemperatureRatePerMinute, value); }
    public double HumidityRatePerMinute { get => _humidityRatePerMinute; set => SetProperty(ref _humidityRatePerMinute, value); }
    public double CO2RatePerMinute { get => _co2RatePerMinute; set => SetProperty(ref _co2RatePerMinute, value); }
    public double NH3RatePerMinute { get => _nh3RatePerMinute; set => SetProperty(ref _nh3RatePerMinute, value); }
    public double WindSpeedRatePerMinute { get => _windSpeedRatePerMinute; set => SetProperty(ref _windSpeedRatePerMinute, value); }
    public double PressureRatePerMinute { get => _pressureRatePerMinute; set => SetProperty(ref _pressureRatePerMinute, value); }
    public int? StepAfterSeconds { get => _stepAfterSeconds; set => SetProperty(ref _stepAfterSeconds, value); }
    public double OutdoorTemperatureStepDelta { get => _outdoorTemperatureStepDelta; set => SetProperty(ref _outdoorTemperatureStepDelta, value); }
    public double IndoorTemperatureStepDelta { get => _indoorTemperatureStepDelta; set => SetProperty(ref _indoorTemperatureStepDelta, value); }
    public double HumidityStepDelta { get => _humidityStepDelta; set => SetProperty(ref _humidityStepDelta, value); }
    public double CO2StepDelta { get => _co2StepDelta; set => SetProperty(ref _co2StepDelta, value); }
    public double NH3StepDelta { get => _nh3StepDelta; set => SetProperty(ref _nh3StepDelta, value); }
    public double WindSpeedStepDelta { get => _windSpeedStepDelta; set => SetProperty(ref _windSpeedStepDelta, value); }
    public double PressureStepDelta { get => _pressureStepDelta; set => SetProperty(ref _pressureStepDelta, value); }

    public void Load(EnvironmentSimulationSignalProfile profile)
    {
        OutdoorTemperatureRatePerMinute = profile.OutdoorTemperatureRatePerMinute;
        IndoorTemperatureRatePerMinute = profile.IndoorTemperatureRatePerMinute;
        HumidityRatePerMinute = profile.HumidityRatePerMinute;
        CO2RatePerMinute = profile.CO2RatePerMinute;
        NH3RatePerMinute = profile.NH3RatePerMinute;
        WindSpeedRatePerMinute = profile.WindSpeedRatePerMinute;
        PressureRatePerMinute = profile.PressureRatePerMinute;
        StepAfterSeconds = profile.StepAfterSeconds;
        OutdoorTemperatureStepDelta = profile.OutdoorTemperatureStepDelta;
        IndoorTemperatureStepDelta = profile.IndoorTemperatureStepDelta;
        HumidityStepDelta = profile.HumidityStepDelta;
        CO2StepDelta = profile.CO2StepDelta;
        NH3StepDelta = profile.NH3StepDelta;
        WindSpeedStepDelta = profile.WindSpeedStepDelta;
        PressureStepDelta = profile.PressureStepDelta;
    }

    public EnvironmentSimulationSignalProfile ToSignalProfile() =>
        new()
        {
            OutdoorTemperatureRatePerMinute = OutdoorTemperatureRatePerMinute,
            IndoorTemperatureRatePerMinute = IndoorTemperatureRatePerMinute,
            HumidityRatePerMinute = HumidityRatePerMinute,
            CO2RatePerMinute = CO2RatePerMinute,
            NH3RatePerMinute = NH3RatePerMinute,
            WindSpeedRatePerMinute = WindSpeedRatePerMinute,
            PressureRatePerMinute = PressureRatePerMinute,
            StepAfterSeconds = StepAfterSeconds,
            OutdoorTemperatureStepDelta = OutdoorTemperatureStepDelta,
            IndoorTemperatureStepDelta = IndoorTemperatureStepDelta,
            HumidityStepDelta = HumidityStepDelta,
            CO2StepDelta = CO2StepDelta,
            NH3StepDelta = NH3StepDelta,
            WindSpeedStepDelta = WindSpeedStepDelta,
            PressureStepDelta = PressureStepDelta
        };

    public string BuildRateSummary()
    {
        var items = new List<string>();

        Append(items, "室外温度", OutdoorTemperatureRatePerMinute, "°C/min");
        Append(items, "舍内温度", IndoorTemperatureRatePerMinute, "°C/min");
        Append(items, "湿度", HumidityRatePerMinute, "%/min");
        Append(items, "CO2", CO2RatePerMinute, "ppm/min");
        Append(items, "NH3", NH3RatePerMinute, "ppm/min");
        Append(items, "风速", WindSpeedRatePerMinute, "m/s/min");
        Append(items, "静压", PressureRatePerMinute, "Pa/min");
        AppendStep(items, StepAfterSeconds, "舍内温度", IndoorTemperatureStepDelta, "°C");
        AppendStep(items, StepAfterSeconds, "湿度", HumidityStepDelta, "%");
        AppendStep(items, StepAfterSeconds, "CO2", CO2StepDelta, "ppm");
        AppendStep(items, StepAfterSeconds, "静压", PressureStepDelta, "Pa");

        return items.Count == 0 ? "无动态漂移" : string.Join(" | ", items);
    }

    private static void Append(ICollection<string> target, string label, double value, string unit)
    {
        if (Math.Abs(value) < double.Epsilon)
        {
            return;
        }

        target.Add($"{label} {value:+0.###;-0.###;0} {unit}");
    }

    private static void AppendStep(ICollection<string> target, int? stepAfterSeconds, string label, double value, string unit)
    {
        if (stepAfterSeconds is null || Math.Abs(value) < double.Epsilon)
        {
            return;
        }

        target.Add($"{stepAfterSeconds.Value}s后 {label} {value:+0.###;-0.###;0} {unit}");
    }
}

public sealed record SimulationKeyValueRowViewModel(string Name, string Value);

public sealed record SimulationEventRowViewModel(
    string Time,
    string Type,
    string Label,
    string Details);

public sealed record SimulationSampleRowViewModel(
    DateTimeOffset Timestamp,
    string Time,
    string Elapsed,
    string Mode,
    string Level,
    string RequestedLevel,
    string Action,
    string IndoorTemperature,
    string PlannedAirVolume,
    string CycleAdjustment,
    string Cycle,
    string Reason,
    EnvironmentControlTickResult Tick);

public sealed record SimulationFanZoneViewModel(
    string Title,
    string Hint,
    IReadOnlyList<SimulationEquipmentCardViewModel> Items);

public sealed record SimulationEquipmentCardViewModel(
    string Name,
    string Status,
    string Value,
    string Detail,
    string Background,
    string Border);

public sealed record SimulationInletCardViewModel(
    string Name,
    string Status,
    string Opening,
    string Detail,
    string Background,
    string Border);

public sealed record SimulationCycleMetricViewModel(
    string Title,
    string Value,
    string Detail,
    string AccentBrush,
    string BackgroundBrush);

public sealed record SimulationCycleBandViewModel(
    double TotalWidth,
    bool ShowOriginalOverlay,
    double OriginalLaneWidth,
    double OriginalOpenWidth,
    double CurrentLaneWidth,
    double CurrentOpenWidth,
    double CurrentCursorLeft,
    double CurrentLabelLeft,
    string StartLabel,
    string CurrentLabel,
    string OriginalSummary,
    string CurrentSummary,
    string AxisEndLabel);

public abstract record SimulationInstructionLogRowViewModel;

public sealed record SimulationInstructionGroupRowViewModel(
    string Title,
    string Summary) : SimulationInstructionLogRowViewModel;

public sealed record SimulationInstructionEntryRowViewModel(
    string Time,
    string Equipment,
    string Action,
    string Value,
    string Cycle,
    string Reason,
    bool IsLatest,
    string Background) : SimulationInstructionLogRowViewModel;

public sealed record SimulationInstructionEquipmentFilter(string Key, string Title)
{
    public const string AllKey = "__all__";

    public static SimulationInstructionEquipmentFilter CreateAll() => new(AllKey, "全部设备");
}

public sealed record SimulationTimelinePoint(DateTime Time, double Value);

public sealed record SimulationCycleBoundaryViewModel(
    int Sequence,
    DateTime StartTime,
    DateTime EndTime,
    bool IsFrozen);

public sealed record SimulationQuickScenarioOption(
    string Key,
    string Title,
    string Description,
    Func<EnvironmentControlConfiguration, EnvironmentControlScenario> CreateScenario,
    string? SignalPresetKey);

public sealed record SimulationSignalPresetOption(
    string Key,
    string Title,
    string Description,
    Action<SimulationSignalInputViewModel> Apply);
