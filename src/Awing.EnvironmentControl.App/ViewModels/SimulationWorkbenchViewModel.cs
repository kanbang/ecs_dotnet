using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Awing.EnvironmentControl.App.Services;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Simulation.Models;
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
    private static readonly JsonSerializerOptions ClipboardJsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly EnvironmentControlConfiguration _configuration;
    private readonly SimulationSessionAppService _sessionService;
    private readonly SimulationCycleSnapshotService _cycleSnapshotService;
    private readonly SimulationTimelineProjectionService _timelineProjectionService;
    private readonly SimulationWorkbenchOverviewService _overviewService;
    private readonly SimulationInstructionLogService _instructionLogService;
    private readonly SimulationEnvironmentStatusService _environmentStatusService;
    private readonly DateTimeAxis _sharedTimeAxis;
    private readonly Axis _airVolumeAxis;
    private readonly Axis _modeAxis;
    private readonly Axis _levelAxis;
    private readonly Axis _actionAxis;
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
        _sessionService = new SimulationSessionAppService();
        SimulationInput = ScenarioInputViewModel.FromInput(EnvironmentControlInputFactory.CreateDefault(configuration));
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
        _variableFanCatalog = configuration.Ventilation.TransitionalLevels
            .SelectMany(level => level.VariableFanUnitList)
            .Concat(configuration.Ventilation.LongitudinalLevels.SelectMany(level => level.VariableFanUnitList))
            .Select(fan => fan.Name ?? fan.ModelName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _cycleSnapshotService = new SimulationCycleSnapshotService(configuration, _variableFanCatalog);
        _timelineProjectionService = new SimulationTimelineProjectionService();
        _overviewService = new SimulationWorkbenchOverviewService();
        _instructionLogService = new SimulationInstructionLogService();
        _environmentStatusService = new SimulationEnvironmentStatusService();

        _session = CreateSession(SimulationInput.ToInput(), SignalInput.ToSignalProfile());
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

            Replace(InstructionRows, _instructionLogService.BuildRows(_session.DispatchedCommands, _selectedInstructionEquipment.Key));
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
        _session = CreateSession(SimulationInput.ToInput(), SignalInput.ToSignalProfile());
        RaiseSessionFlags();
        RebuildProjection(resetViewport: true);
    }

    public void ApplyDefaultTestOverrides()
    {
        SimulationInput.CurrentQuantity = 40000;
        SimulationInput.AllowLongitudinalVentilation = true;
    }

    public void ApplyQuickScenario(string key)
    {
        var option = QuickScenarios.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
        if (option is null)
        {
            return;
        }

        SimulationInput.Load(option.CreateInput(_configuration));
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

    public void AddSignalEvent()
    {
        SignalInput.AddEvent();
        ApplyInput();
    }

    public void RemoveSignalEvent(Guid id)
    {
        SignalInput.RemoveEvent(id);
        ApplyInput();
    }

    public string BuildCurrentStateClipboardText()
    {
        var tick = _session.LastTickResult;
        var builder = new StringBuilder();
        builder.AppendLine("# Environment Control Current State");
        builder.AppendLine();
        builder.AppendLine("请基于以下真实快照分析当前环控控制结果，重点解释模式、档位、风量、周期、触发规则和状态记忆。");
        builder.AppendLine();

        builder.AppendLine("## Session");
        builder.AppendLine(SerializeForClipboard(new
        {
            _session.Status,
            CurrentTime = _session.TimeSource.CurrentTime,
            ExecutionClockTime = _executionClockTime,
            _session.Options,
            BaselineInput = _session.InputSource.BaselineInput,
            SignalProfile = _session.InputSource.SignalProfile,
            TickHistoryCount = _session.TickHistory.Count,
            DispatchedCommandCount = _session.DispatchedCommands.Count,
            SelectedSampleTime = SelectedSample?.Timestamp
        }));
        builder.AppendLine();

        if (tick is null)
        {
            builder.AppendLine("## Note");
            builder.AppendLine("当前还没有生成 Tick，可以先单步推进或启动模拟。");
            return builder.ToString();
        }

        builder.AppendLine("## Tick");
        builder.AppendLine(SerializeForClipboard(new
        {
            tick.Timestamp,
            tick.DesiredMode,
            tick.Mode,
            tick.Level,
            tick.RequestedLevel,
            tick.ExecutionPhase,
            tick.RawDemandAirVolume,
            tick.ConstrainedDemandAirVolume,
            tick.SelectedDemandAirVolume,
            tick.ExecutedAirVolume,
            tick.PlannedAirVolume,
            tick.Reason,
            tick.TriggeredRules
        }));
        builder.AppendLine();

        builder.AppendLine("## InputFrame");
        builder.AppendLine(SerializeForClipboard(tick.InputFrame));
        builder.AppendLine();

        builder.AppendLine("## Context");
        builder.AppendLine(SerializeForClipboard(tick.Context));
        builder.AppendLine();

        builder.AppendLine("## StateBefore");
        builder.AppendLine(SerializeForClipboard(ProjectState(tick.StateBefore)));
        builder.AppendLine();

        builder.AppendLine("## StateAfter");
        builder.AppendLine(SerializeForClipboard(ProjectState(tick.StateAfter)));
        builder.AppendLine();

        builder.AppendLine("## CurrentCycle");
        builder.AppendLine(SerializeForClipboard(ProjectCycle(tick.CurrentCycle)));
        builder.AppendLine();

        builder.AppendLine("## PlannedCycles");
        builder.AppendLine(SerializeForClipboard(tick.PlannedCycles.Select(ProjectCycle).ToList()));
        builder.AppendLine();

        builder.AppendLine("## Commands");
        builder.AppendLine(SerializeForClipboard(tick.Commands.Select(ProjectCommand).ToList()));
        builder.AppendLine();

        builder.AppendLine("## Events");
        builder.AppendLine(SerializeForClipboard(tick.Events.Select(ProjectEvent).ToList()));

        return builder.ToString();
    }

    private static object ProjectState(EnvironmentControlState state) =>
        new
        {
            state.CurrentMode,
            state.CurrentLevel,
            state.CurrentExecutionPhase,
            state.CurrentCycleSequence,
            state.CurrentCycleStartTime,
            state.CurrentCycleEndTime,
            state.FreezeLeadTime,
            state.PreviousDemandAirVolume,
            state.PreviousExecutedAirVolume,
            state.PreviousIndoorAverageTemperature,
            state.CurrentAirInletOpeningPercent,
            state.CurrentVariableFanFrequency,
            state.CurrentAlternateSlot,
            state.CurrentPlanRevision,
            state.LastModeOrLevelChangeTimestamp,
            state.LastAirVolumeChangeTimestamp,
            state.MiniTrend,
            state.TranMiniAdjustmentTrend,
            state.LongitudinalAdjustmentTrend,
            state.CrossModeTransition,
            PublishedCycles = state.PublishedCycles.Select(ProjectCycle).ToList(),
            EquipmentStates = state.EquipmentStates.Select(item => new
            {
                item.EquipmentId,
                item.IsRunning,
                item.AccumulatedOpenTime,
                item.AccumulatedCloseTime,
                item.LastChangedAt
            }).ToList()
        };

    private static object? ProjectCycle(VentilationCyclePlan? cycle) =>
        cycle is null
            ? null
            : new
            {
                cycle.CycleId,
                cycle.CycleSequence,
                cycle.PlanRevision,
                cycle.StartTime,
                cycle.EndTime,
                DurationSeconds = (cycle.EndTime - cycle.StartTime).TotalSeconds,
                cycle.IsFrozen,
                cycle.Mode,
                cycle.Level,
                cycle.TargetAirVolume,
                cycle.PlannedAirVolume,
                cycle.VariableFanFrequency,
                cycle.FanOpenDurationSeconds,
                cycle.AlternateRunCount,
                cycle.AirInletOpeningPercent,
                cycle.WasAdjustedInCycle,
                cycle.OriginalFanOpenDurationSeconds,
                OriginalEndTime = cycle.OriginalEndTime,
                cycle.InCycleAdjustmentSummary,
                Commands = cycle.Commands.Select(ProjectCommand).ToList()
            };

    private static object ProjectCommand(ControlCommand command) =>
        new
        {
            command.Timestamp,
            Kind = command.CommandType,
            TargetType = command.EquipmentType,
            TargetKey = command.EquipmentId,
            Action = command.CommandType,
            NumericValue = command.Value,
            command.Unit,
            command.Reason,
            command.CycleId,
            command.CycleSequence
        };

    private static object ProjectEvent(EnvironmentControlEvent item) =>
        new
        {
            item.Timestamp,
            item.Type,
            item.Label,
            item.Details,
            item.CycleId,
            item.CycleSequence
        };

    private static string SerializeForClipboard(object? value) =>
        JsonSerializer.Serialize(value, ClipboardJsonOptions);

    public void ApplyInput()
    {
        _session.InputSource.Update(
            SimulationInput.ToInput(_session.TimeSource.CurrentTime),
            SignalInput.ToSignalProfile(),
            _session.TimeSource.CurrentTime);
        RebuildProjection();
    }

    public void StepOnce()
    {
        EnsureSessionOptions();
        _sessionService.Step(_session);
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

        _sessionService.Advance(_session, steps);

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
        EnvironmentControlInput input,
        EnvironmentSimulationSignalProfile signalProfile)
    {
        var startTime = DateTimeOffset.Now;
        return _sessionService.CreateSession(_configuration, input, signalProfile, SimulationStepSeconds, PlaybackSpeed, PlanningCycleCount, startTime);
    }

    private void EnsureSessionOptions()
    {
        _sessionService.UpdateSessionOptions(_session, SimulationInput.ToInput(_session.TimeSource.CurrentTime), SignalInput.ToSignalProfile(), SimulationStepSeconds, PlaybackSpeed, PlanningCycleCount);

        OnPropertyChanged(nameof(SimulationStepSecondsSlider));
        OnPropertyChanged(nameof(PlaybackSpeedSlider));
        OnPropertyChanged(nameof(PlanningCycleCountSlider));
    }

    private void RebuildProjection(bool resetViewport = false)
    {
        var history = _session.TickHistory.OrderBy(item => item.Timestamp).ToList();
        var tick = _session.LastTickResult;
        var now = _session.TimeSource.CurrentTime;
        var projection = _timelineProjectionService.Build(history, tick, now);

        _levelCodeMap.Clear();
        foreach (var item in projection.LevelCodeMap)
        {
            _levelCodeMap[item.Key] = item.Value;
        }

        TimelineRangeLabel = projection.TimelineRangeLabel;
        _timelineDataMinTicks = projection.TimelineBounds.MinTicks;
        _timelineDataMaxTicks = projection.TimelineBounds.MaxTicks;
        _airVolumeAxis.MaxLimit = projection.AirVolumeAxisMax;
        _levelAxis.MaxLimit = projection.LevelAxisMax;
        _actionAxis.MaxLimit = projection.ActionAxisMax;
        AirVolumeSeries = projection.AirVolumeSeries;
        EnvironmentSeries = projection.EnvironmentSeries;
        ModeSeries = projection.ModeSeries;
        LevelSeries = projection.LevelSeries;
        ActionSeries = projection.ActionSeries;
        AirVolumeDemandPoints = projection.AirVolumeDemandPoints;
        AirVolumeExecutedPoints = projection.AirVolumeExecutedPoints;
        AirVolumePlannedPoints = projection.AirVolumePlannedPoints;
        TimelineCycleBoundaries = projection.TimelineCycleBoundaries;
        AirVolumeSections = projection.Sections.WithCycles;
        ModeSections = projection.Sections.CurrentOnly;
        LevelSections = projection.Sections.CurrentOnly;
        ActionSections = projection.Sections.CurrentOnly;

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
        return _overviewService.BuildSummaryRows(
            tick,
            now,
            executionNow,
            new SimulationSessionSummaryContext(
                _session.Status.ToString(),
                _session.CommandScheduleState.Commands,
                _session.CommandScheduleState.Commands.Count,
                _session.DispatchedCommands.Count,
                SignalInput.BuildRateSummary()));
    }

    private IReadOnlyList<SimulationEventRowViewModel> BuildEventRows(IReadOnlyList<EnvironmentControlTickResult> history) =>
        _overviewService.BuildEventRows(history);

    private IReadOnlyList<SimulationSampleRowViewModel> BuildSampleRows(
        IReadOnlyList<EnvironmentControlTickResult> history,
        DateTimeOffset sessionStartTime) =>
        _overviewService.BuildSampleRows(history, sessionStartTime);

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
            var emptyDetails = SimulationSelectedSampleDetails.Empty;
            SampleSelectionSummary = emptyDetails.SelectionSummary;
            SelectedSampleReason = emptyDetails.Reason;
            SelectedSampleAdjustmentSummary = emptyDetails.AdjustmentSummary;
            SelectedCycleVisualSummary = "选中采样点后，这里会显示当前周期的时序快照。";
            SelectedCycleKeyFacts = string.Empty;
            SelectedCycleBand = null;
            Replace(FanZones, []);
            Replace(AirInletCards, []);
            Replace(SelectedCycleMetrics, []);
            return;
        }

        var details = _overviewService.BuildSelectedSampleDetails(tick);
        SampleSelectionSummary = details.SelectionSummary;
        SelectedSampleReason = details.Reason;
        SelectedSampleAdjustmentSummary = details.AdjustmentSummary;
        var snapshot = _cycleSnapshotService.Build(tick, _session.TickHistory);
        SelectedCycleVisualSummary = snapshot.VisualSummary;
        SelectedCycleKeyFacts = snapshot.KeyFacts;
        SelectedCycleBand = snapshot.Band;
        Replace(SelectedCycleMetrics, snapshot.Metrics);
        Replace(AirInletCards, snapshot.AirInletCards);
        Replace(FanZones, snapshot.FanZones);
    }

    private void RefreshInstructionLog()
    {
        Replace(InstructionEquipmentFilters, _instructionLogService.BuildEquipmentFilters(_session.DispatchedCommands));
        if (!InstructionEquipmentFilters.Any(item => string.Equals(item.Key, _selectedInstructionEquipment.Key, StringComparison.Ordinal)))
        {
            _selectedInstructionEquipment = InstructionEquipmentFilters[0];
            OnPropertyChanged(nameof(SelectedInstructionEquipment));
        }

        Replace(InstructionRows, _instructionLogService.BuildRows(_session.DispatchedCommands, _selectedInstructionEquipment.Key));
    }

    private void DispatchInstructionsUpTo(DateTimeOffset targetTime)
    {
        var dueCommands = _sessionService.AdvanceExecution(_session, targetTime);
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

    private void RaiseSessionFlags()
    {
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsStopped));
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

    private void UpdateEnvironmentStatus(EnvironmentControlTickResult? tick, DateTimeOffset now)
    {
        var status = _environmentStatusService.Build(tick, now, _session.InputSource);
        EnvironmentSnapshotSummary = status.EnvironmentSummary;
        DriftStatusSummary = status.DriftSummary;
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

    private static IReadOnlyList<SimulationQuickScenarioOption> BuildQuickScenarios() =>
    [
        new SimulationQuickScenarioOption(
            "default",
            "默认稳态",
            "适合作为人工微调起点，先看基础控制节奏。",
            configuration => CreateQuickScenarioBaseInput(configuration),
            "steady"),
        new SimulationQuickScenarioOption(
            "morning-warmup",
            "清晨升温",
            "夜间结束后舍温偏低，观察从保温向过渡通风的恢复。",
            configuration => CloneInput(
                CreateQuickScenarioBaseInput(configuration),
                isDaytime: true,
                heatingActive: true,
                outdoorTemperature: 12,
                indoorAverageTemperature: 22.5,
                indoorHumidity: 72,
                co2: 1600,
                pressure: 8),
            "warming"),
        new SimulationQuickScenarioOption(
            "hot-humid",
            "午后高温高湿",
            "适合看过渡风量拉升、除湿条件和纵向切换窗口。",
            configuration => CloneInput(
                CreateQuickScenarioBaseInput(configuration),
                isDaytime: true,
                outdoorTemperature: 33,
                indoorAverageTemperature: 35,
                indoorHumidity: 86,
                co2: 1200,
                nh3: 8,
                windSpeed: 1.8,
                pressure: 18,
                wetCurtainActive: true),
            "heat-rise"),
        new SimulationQuickScenarioOption(
            "dehumidify",
            "高湿待除湿",
            "湿度高但温度不算极端，便于单看除湿增风。",
            configuration => CloneInput(
                CreateQuickScenarioBaseInput(configuration),
                isDaytime: false,
                outdoorTemperature: 18,
                indoorAverageTemperature: 26,
                indoorHumidity: 92,
                co2: 900,
                nh3: 4,
                pressure: 12,
                allowDehumidification: true,
                wetCurtainActive: false,
                heatingActive: false),
            "humid-build"),
        new SimulationQuickScenarioOption(
            "co2-high",
            "CO2 快速累积",
            "看气体规则是否优先增风，以及与当前模式的叠加效果。",
            configuration => CloneInput(
                CreateQuickScenarioBaseInput(configuration),
                isDaytime: false,
                outdoorTemperature: 16,
                indoorAverageTemperature: 25.5,
                indoorHumidity: 74,
                co2: 3200,
                nh3: 5,
                pressure: 10,
                allowLongitudinalVentilation: false),
            "gas-build"),
        new SimulationQuickScenarioOption(
            "nh3-high",
            "NH3 排氨",
            "适合验证氨气超限时的提风动作和事件流。",
            configuration => CloneInput(
                CreateQuickScenarioBaseInput(configuration),
                isDaytime: true,
                outdoorTemperature: 21,
                indoorAverageTemperature: 27,
                indoorHumidity: 70,
                co2: 1100,
                nh3: 28,
                windSpeed: 1.2,
                pressure: 14),
            "gas-build"),
        new SimulationQuickScenarioOption(
            "night-keep-warm",
            "夜间保温",
            "观察低温、禁纵向、加热开启时的小通风保持。",
            configuration => CloneInput(
                CreateQuickScenarioBaseInput(configuration),
                isDaytime: false,
                outdoorTemperature: 6,
                indoorAverageTemperature: 21,
                indoorHumidity: 68,
                co2: 1500,
                nh3: 3,
                pressure: 6,
                heatingActive: true,
                allowLongitudinalVentilation: false),
            "steady"),
        new SimulationQuickScenarioOption(
            "longitudinal-window",
            "纵向切换窗口",
            "室内外温度和风速都接近纵向门槛，适合调试切换边界。",
            configuration => CloneInput(
                CreateQuickScenarioBaseInput(configuration),
                isDaytime: true,
                outdoorTemperature: 28,
                indoorAverageTemperature: 31,
                indoorHumidity: 66,
                co2: 900,
                nh3: 2,
                windSpeed: 2.8,
                pressure: 20,
                allowLongitudinalVentilation: true),
            "heat-rise"),
        new SimulationQuickScenarioOption(
            "in-cycle-upgrade",
            "停机后增风",
            "先在较低过渡档运行，等风机停下后再抬高需求，便于观察当前周期被提前结束。",
            configuration => CloneInput(
                CreateQuickScenarioBaseInput(configuration),
                isDaytime: true,
                outdoorTemperature: 22,
                indoorAverageTemperature: 27.1,
                indoorHumidity: 74,
                co2: 980,
                nh3: 3,
                pressure: 10,
                allowLongitudinalVentilation: false,
                wetCurtainActive: false,
                heatingActive: false),
            "post-stop-upgrade"),
        new SimulationQuickScenarioOption(
            "in-cycle-downgrade",
            "运行中减风",
            "让固定风机仍在运行时降低需求，便于观察开机时长被缩短。",
            configuration => CloneInput(
                CreateQuickScenarioBaseInput(configuration),
                isDaytime: true,
                outdoorTemperature: 22,
                indoorAverageTemperature: 23,
                indoorHumidity: 70,
                co2: 500,
                nh3: 0,
                pressure: 10,
                allowLongitudinalVentilation: false,
                wetCurtainActive: false,
                heatingActive: false),
            "run-downgrade")
    ];

    private static EnvironmentControlInput CreateQuickScenarioBaseInput(EnvironmentControlConfiguration configuration) =>
        CloneInput(EnvironmentControlInputFactory.CreateDefault(configuration), overrideCurrentQuantity: 40000);

    private static EnvironmentControlInput CloneInput(
        EnvironmentControlInput source,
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
            Timestamp = source.Timestamp,
            BatchStartTime = source.BatchStartTime,
            DayAge = overrideDayAge ?? source.DayAge,
            CurrentQuantity = overrideCurrentQuantity ?? source.CurrentQuantity,
            OutdoorTemp = outdoorTemperature ?? source.OutdoorTemp,
            IndoorAvgTemp = indoorAverageTemperature ?? source.IndoorAvgTemp,
            Humidity = indoorHumidity ?? source.Humidity,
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
            "post-stop-upgrade",
            "停机后增风",
            "循环风机已停后再抬高需求，触发当前周期提前结束，让下一周期更快到来。",
            input => input.Load(new EnvironmentSimulationSignalProfile
            {
                StepEvents =
                [
                    new EnvironmentSimulationStepEvent
                    {
                        AfterSeconds = 65,
                        IndoorTemperatureDelta = 4.2,
                        HumidityDelta = 8,
                        CO2Delta = 1800,
                        PressureDelta = 4
                    }
                ]
            })),
        new SimulationSignalPresetOption(
            "run-upgrade",
            "运行中增风",
            "风机仍在运行时抬高需求，观察当前开机段被拉长。",
            input => input.Load(new EnvironmentSimulationSignalProfile
            {
                StepEvents =
                [
                    new EnvironmentSimulationStepEvent
                    {
                        AfterSeconds = 15,
                        IndoorTemperatureDelta = 3.2,
                        HumidityDelta = 6,
                        CO2Delta = 1200,
                        PressureDelta = 3
                    }
                ]
            })),
        new SimulationSignalPresetOption(
            "run-downgrade",
            "运行中减风",
            "风机仍在运行时降低需求，观察当前开机段缩短到新的目标。",
            input => input.Load(new EnvironmentSimulationSignalProfile
            {
                StepEvents =
                [
                    new EnvironmentSimulationStepEvent
                    {
                        AfterSeconds = 20,
                        IndoorTemperatureDelta = -3.2,
                        HumidityDelta = -6,
                        CO2Delta = -900,
                        PressureDelta = -2
                    }
                ]
            })),
        new SimulationSignalPresetOption(
            "dehumidify-hit",
            "湿度触发除湿",
            "把湿度一步推高到除湿门槛以上，验证除湿加风链路。",
            input => input.Load(new EnvironmentSimulationSignalProfile
            {
                StepEvents =
                [
                    new EnvironmentSimulationStepEvent
                    {
                        AfterSeconds = 25,
                        HumidityDelta = 18
                    }
                ]
            })),
        new SimulationSignalPresetOption(
            "co2-hit",
            "CO2超限增风",
            "把 CO2 一步推高到上限以上，验证气体规则加风。",
            input => input.Load(new EnvironmentSimulationSignalProfile
            {
                StepEvents =
                [
                    new EnvironmentSimulationStepEvent
                    {
                        AfterSeconds = 25,
                        CO2Delta = 2200
                    }
                ]
            })),
        new SimulationSignalPresetOption(
            "clear-disturbance",
            "清空事件",
            "保留当前趋势，仅清空事件列表。",
            input => input.ClearStageDisturbance())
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

    public double OutdoorTemperatureRatePerMinute { get => _outdoorTemperatureRatePerMinute; set => SetSignalProperty(ref _outdoorTemperatureRatePerMinute, value); }
    public double IndoorTemperatureRatePerMinute { get => _indoorTemperatureRatePerMinute; set => SetSignalProperty(ref _indoorTemperatureRatePerMinute, value); }
    public double HumidityRatePerMinute { get => _humidityRatePerMinute; set => SetSignalProperty(ref _humidityRatePerMinute, value); }
    public double CO2RatePerMinute { get => _co2RatePerMinute; set => SetSignalProperty(ref _co2RatePerMinute, value); }
    public double NH3RatePerMinute { get => _nh3RatePerMinute; set => SetSignalProperty(ref _nh3RatePerMinute, value); }
    public double WindSpeedRatePerMinute { get => _windSpeedRatePerMinute; set => SetSignalProperty(ref _windSpeedRatePerMinute, value); }
    public double PressureRatePerMinute { get => _pressureRatePerMinute; set => SetSignalProperty(ref _pressureRatePerMinute, value); }

    public ObservableCollection<SimulationSignalEventItemViewModel> EventItems { get; } = [];

    public string ContinuousSummary => BuildContinuousSummary();

    public string DisturbanceSummary => BuildDisturbanceSummary();

    public string PatternSummary => $"{ContinuousSummary} {DisturbanceSummary}".Trim();

    public void Load(EnvironmentSimulationSignalProfile profile)
    {
        LoadContinuous(profile);
        LoadStageDisturbance(profile);
    }

    public void LoadContinuous(EnvironmentSimulationSignalProfile profile)
    {
        OutdoorTemperatureRatePerMinute = profile.OutdoorTemperatureRatePerMinute;
        IndoorTemperatureRatePerMinute = profile.IndoorTemperatureRatePerMinute;
        HumidityRatePerMinute = profile.HumidityRatePerMinute;
        CO2RatePerMinute = profile.CO2RatePerMinute;
        NH3RatePerMinute = profile.NH3RatePerMinute;
        WindSpeedRatePerMinute = profile.WindSpeedRatePerMinute;
        PressureRatePerMinute = profile.PressureRatePerMinute;
    }

    public void LoadStageDisturbance(EnvironmentSimulationSignalProfile profile)
    {
        ClearStageDisturbance();

        var events = profile.StepEvents.Count > 0
            ? profile.StepEvents
            : BuildLegacyEvents(profile);

        foreach (var item in events)
        {
            AddEvent(new SimulationSignalEventItemViewModel(
                item.AfterSeconds,
                item.OutdoorTemperatureDelta,
                item.IndoorTemperatureDelta,
                item.HumidityDelta,
                item.CO2Delta,
                item.NH3Delta,
                item.WindSpeedDelta,
                item.PressureDelta));
        }
    }

    public void ClearStageDisturbance()
    {
        foreach (var item in EventItems.ToList())
        {
            item.PropertyChanged -= EventItem_PropertyChanged;
        }

        EventItems.Clear();
        RaiseEventSummariesChanged();
    }

    public void AddEvent()
    {
        var defaultSeconds = EventItems.Count == 0
            ? 60
            : EventItems.Max(item => item.AfterSeconds) + 30;
        AddEvent(new SimulationSignalEventItemViewModel(defaultSeconds, 0, 0, 0, 0, 0, 0, 0));
    }

    public void RemoveEvent(Guid id)
    {
        var item = EventItems.FirstOrDefault(entry => entry.Id == id);
        if (item is null)
        {
            return;
        }

        item.PropertyChanged -= EventItem_PropertyChanged;
        EventItems.Remove(item);
        RaiseEventSummariesChanged();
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
            StepEvents = EventItems
                .OrderBy(item => item.AfterSeconds)
                .Select(item => item.ToStepEvent())
                .ToList()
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
        foreach (var item in EventItems.OrderBy(entry => entry.AfterSeconds))
        {
            AppendStep(items, item.AfterSeconds, "舍内温度", item.IndoorTemperatureDelta, "°C");
            AppendStep(items, item.AfterSeconds, "湿度", item.HumidityDelta, "%");
            AppendStep(items, item.AfterSeconds, "CO2", item.CO2Delta, "ppm");
            AppendStep(items, item.AfterSeconds, "静压", item.PressureDelta, "Pa");
        }

        return items.Count == 0 ? "无连续漂移或阶段扰动" : string.Join(" | ", items);
    }

    private bool SetSignalProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (!SetProperty(ref field, value, propertyName))
        {
            return false;
        }

        OnPropertyChanged(nameof(ContinuousSummary));
        OnPropertyChanged(nameof(DisturbanceSummary));
        OnPropertyChanged(nameof(PatternSummary));
        return true;
    }

    private string BuildContinuousSummary()
    {
        var hasContinuousRise = IndoorTemperatureRatePerMinute > 0.01
            || OutdoorTemperatureRatePerMinute > 0.01
            || HumidityRatePerMinute > 0.01
            || CO2RatePerMinute > 0.01;

        if (hasContinuousRise)
        {
            return "趋势：当前处于持续抬升。";
        }

        var hasContinuousDrop = IndoorTemperatureRatePerMinute < -0.01
            || OutdoorTemperatureRatePerMinute < -0.01
            || HumidityRatePerMinute < -0.01
            || CO2RatePerMinute < -0.01
            || NH3RatePerMinute < -0.01
            || WindSpeedRatePerMinute < -0.01
            || PressureRatePerMinute < -0.01;

        if (hasContinuousDrop)
        {
            return "趋势：当前处于持续回落。";
        }

        return "趋势：当前稳定。";
    }

    private string BuildDisturbanceSummary()
    {
        if (EventItems.Count == 0)
        {
            return "事件：未设置。";
        }

        return $"事件：已配置 {EventItems.Count} 条，最早 {EventItems.Min(item => item.AfterSeconds)}s，最晚 {EventItems.Max(item => item.AfterSeconds)}s。";
    }

    private void AddEvent(SimulationSignalEventItemViewModel item)
    {
        item.PropertyChanged += EventItem_PropertyChanged;
        EventItems.Add(item);
        RaiseEventSummariesChanged();
    }

    private void EventItem_PropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        RaiseEventSummariesChanged();

    private void RaiseEventSummariesChanged()
    {
        OnPropertyChanged(nameof(EventItems));
        OnPropertyChanged(nameof(DisturbanceSummary));
        OnPropertyChanged(nameof(PatternSummary));
    }

    private static IReadOnlyList<EnvironmentSimulationStepEvent> BuildLegacyEvents(EnvironmentSimulationSignalProfile profile)
    {
        if (profile.StepAfterSeconds is null)
        {
            return Array.Empty<EnvironmentSimulationStepEvent>();
        }

        var item = new EnvironmentSimulationStepEvent
        {
            AfterSeconds = profile.StepAfterSeconds.Value,
            OutdoorTemperatureDelta = profile.OutdoorTemperatureStepDelta,
            IndoorTemperatureDelta = profile.IndoorTemperatureStepDelta,
            HumidityDelta = profile.HumidityStepDelta,
            CO2Delta = profile.CO2StepDelta,
            NH3Delta = profile.NH3StepDelta,
            WindSpeedDelta = profile.WindSpeedStepDelta,
            PressureDelta = profile.PressureStepDelta
        };

        var hasAnyDelta =
            Math.Abs(item.OutdoorTemperatureDelta) > double.Epsilon ||
            Math.Abs(item.IndoorTemperatureDelta) > double.Epsilon ||
            Math.Abs(item.HumidityDelta) > double.Epsilon ||
            Math.Abs(item.CO2Delta) > double.Epsilon ||
            Math.Abs(item.NH3Delta) > double.Epsilon ||
            Math.Abs(item.WindSpeedDelta) > double.Epsilon ||
            Math.Abs(item.PressureDelta) > double.Epsilon;

        return hasAnyDelta ? [item] : Array.Empty<EnvironmentSimulationStepEvent>();
    }

    private static void Append(ICollection<string> target, string label, double value, string unit)
    {
        if (Math.Abs(value) < double.Epsilon)
        {
            return;
        }

        target.Add($"{label} {value:+0.###;-0.###;0} {unit}");
    }

    private static void AppendStep(ICollection<string> target, int stepAfterSeconds, string label, double value, string unit)
    {
        if (Math.Abs(value) < double.Epsilon)
        {
            return;
        }

        target.Add($"{stepAfterSeconds}s触发 {label} {value:+0.###;-0.###;0} {unit}");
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
    Func<EnvironmentControlConfiguration, EnvironmentControlInput> CreateInput,
    string? SignalPresetKey);

public sealed record SimulationSignalPresetOption(
    string Key,
    string Title,
    string Description,
    Action<SimulationSignalInputViewModel> Apply);

public sealed class SimulationSignalEventItemViewModel : ViewModelBase
{
    private int _afterSeconds;
    private double _outdoorTemperatureDelta;
    private double _indoorTemperatureDelta;
    private double _humidityDelta;
    private double _co2Delta;
    private double _nh3Delta;
    private double _windSpeedDelta;
    private double _pressureDelta;

    public SimulationSignalEventItemViewModel(
        int afterSeconds,
        double outdoorTemperatureDelta,
        double indoorTemperatureDelta,
        double humidityDelta,
        double co2Delta,
        double nh3Delta,
        double windSpeedDelta,
        double pressureDelta)
    {
        _afterSeconds = afterSeconds;
        _outdoorTemperatureDelta = outdoorTemperatureDelta;
        _indoorTemperatureDelta = indoorTemperatureDelta;
        _humidityDelta = humidityDelta;
        _co2Delta = co2Delta;
        _nh3Delta = nh3Delta;
        _windSpeedDelta = windSpeedDelta;
        _pressureDelta = pressureDelta;
    }

    public Guid Id { get; } = Guid.NewGuid();

    public int AfterSeconds
    {
        get => _afterSeconds;
        set => SetProperty(ref _afterSeconds, Math.Max(0, value));
    }

    public double OutdoorTemperatureDelta { get => _outdoorTemperatureDelta; set => SetProperty(ref _outdoorTemperatureDelta, value); }
    public double IndoorTemperatureDelta { get => _indoorTemperatureDelta; set => SetProperty(ref _indoorTemperatureDelta, value); }
    public double HumidityDelta { get => _humidityDelta; set => SetProperty(ref _humidityDelta, value); }
    public double CO2Delta { get => _co2Delta; set => SetProperty(ref _co2Delta, value); }
    public double NH3Delta { get => _nh3Delta; set => SetProperty(ref _nh3Delta, value); }
    public double WindSpeedDelta { get => _windSpeedDelta; set => SetProperty(ref _windSpeedDelta, value); }
    public double PressureDelta { get => _pressureDelta; set => SetProperty(ref _pressureDelta, value); }

    public EnvironmentSimulationStepEvent ToStepEvent() =>
        new()
        {
            AfterSeconds = AfterSeconds,
            OutdoorTemperatureDelta = OutdoorTemperatureDelta,
            IndoorTemperatureDelta = IndoorTemperatureDelta,
            HumidityDelta = HumidityDelta,
            CO2Delta = CO2Delta,
            NH3Delta = NH3Delta,
            WindSpeedDelta = WindSpeedDelta,
            PressureDelta = PressureDelta
        };
}

