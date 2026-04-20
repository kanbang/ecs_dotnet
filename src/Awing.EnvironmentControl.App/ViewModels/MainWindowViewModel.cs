using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;
using Awing.EnvironmentControl.App.Services;
using Awing.EnvironmentControl.Domain.Analysis;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Infrastructure;

namespace Awing.EnvironmentControl.App.ViewModels;

public sealed class MainWindowViewModel : ViewModelBase
{
    private readonly EnvironmentControlConfiguration _configuration;
    private readonly EnvironmentControlComputationService _computationService;
    private readonly ResolvedResultReviewStore _reviewStore;
    private readonly ResolvedResultReviewDocument _reviewDocument;
    private readonly FeedbackNoteStore _feedbackStore;

    private string _summary = string.Empty;
    private string _status = string.Empty;
    private string _reviewStatus = string.Empty;
    private string _feedbackStatus = string.Empty;
    private string _feedbackText = string.Empty;

    public MainWindowViewModel(EnvironmentControlConfiguration configuration, string databasePath, string reviewFilePath, string feedbackFilePath)
    {
        _configuration = configuration;
        _computationService = new EnvironmentControlComputationService();
        _reviewStore = new ResolvedResultReviewStore(reviewFilePath);
        _reviewDocument = _reviewStore.Load();
        _feedbackStore = new FeedbackNoteStore(feedbackFilePath);
        var feedbackDocument = _feedbackStore.Load();

        Status = $"数据源: {databasePath}";
        ReviewFilePath = reviewFilePath;
        ReviewStatus = $"测试结果文件: {reviewFilePath}";
        FeedbackFilePath = feedbackFilePath;
        FeedbackText = feedbackDocument.Content;
        FeedbackStatus = $"反馈文件: {feedbackFilePath}";
        EnvironmentInput = ScenarioInputViewModel.FromScenario(EnvironmentControlScenarioFactory.CreateDefault(configuration));
        SimulationWorkbench = new SimulationWorkbenchViewModel(configuration);
        ApplyDefaultTestOverrides(EnvironmentInput);
        SimulationWorkbench.ApplyDefaultTestOverrides();
        SimulationWorkbench.SimulationInput.PropertyChanged += OnSimulationInputPropertyChanged;

        Replace(ParameterGroups, BuildParameterGroups(configuration));
        Replace(GasRuleRows, BuildGasRuleRows(configuration));
        Replace(DayAgeVentilationRows, BuildDayAgeVentilationRows(configuration));
        Replace(DayAgeRespiratoryRows, BuildDayAgeRespiratoryRows(configuration));
        Replace(DayAgeTemperatureRows, BuildDayAgeTemperatureRows(configuration));
        Replace(DayAgeWeatherRows, BuildDayAgeWeatherRows(configuration));
        Replace(DayAgeWeightRows, BuildDayAgeWeightRows(configuration));
        Replace(TransitionalLevelCards, BuildTransitionalLevelCards(configuration));
        Replace(LongitudinalLevelCards, BuildLongitudinalLevelCards(configuration));
        Replace(FanUnitGroupCards, BuildFanUnitGroupCards(configuration));
        Replace(StirringFanOverviewRows, BuildStirringFanOverviewRows(configuration.StirringFan));
        Replace(StirringFanCards, BuildStirringFanCards(configuration.StirringFan));
        InitializeCurveTests(configuration);

        RefreshComputation();
    }

    public string Title { get; } = "鸡舍环境控制配置校验";

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public string ReviewStatus
    {
        get => _reviewStatus;
        private set => SetProperty(ref _reviewStatus, value);
    }

    public string FeedbackStatus
    {
        get => _feedbackStatus;
        private set => SetProperty(ref _feedbackStatus, value);
    }

    public string ReviewFilePath { get; }
    public string FeedbackFilePath { get; }

    public string FeedbackText
    {
        get => _feedbackText;
        set => SetProperty(ref _feedbackText, value);
    }

    public ScenarioInputViewModel EnvironmentInput { get; }
    public SimulationWorkbenchViewModel SimulationWorkbench { get; }

    public ObservableCollection<BusinessGroupViewModel> ParameterGroups { get; } = [];
    public ObservableCollection<GasRuleRowViewModel> GasRuleRows { get; } = [];
    public ObservableCollection<DayAgeVentilationRowViewModel> DayAgeVentilationRows { get; } = [];
    public ObservableCollection<DayAgeRespiratoryRowViewModel> DayAgeRespiratoryRows { get; } = [];
    public ObservableCollection<DayAgeTemperatureRowViewModel> DayAgeTemperatureRows { get; } = [];
    public ObservableCollection<DayAgeWeatherRowViewModel> DayAgeWeatherRows { get; } = [];
    public ObservableCollection<DayAgeWeightRowViewModel> DayAgeWeightRows { get; } = [];
    public IReadOnlyList<DayAgeSelectionMode> DayAgeSelectionModes { get; } = Enum.GetValues<DayAgeSelectionMode>();
    public CurveSelectionTestViewModel VentilationCurveTest { get; } = new();
    public RespiratoryCurveSelectionTestViewModel RespiratoryCurveTest { get; } = new();
    public CurveSelectionTestViewModel TemperatureCurveTest { get; } = new();
    public CurveSelectionTestViewModel WeatherCurveTest { get; } = new();
    public CurveSelectionTestViewModel WeightCurveTest { get; } = new();
    public ObservableCollection<VentilationLevelCardViewModel> TransitionalLevelCards { get; } = [];
    public ObservableCollection<VentilationLevelCardViewModel> LongitudinalLevelCards { get; } = [];
    public ObservableCollection<FanUnitGroupCardViewModel> FanUnitGroupCards { get; } = [];
    public ObservableCollection<BusinessPropertyRowViewModel> StirringFanOverviewRows { get; } = [];
    public ObservableCollection<StructuredCardViewModel> StirringFanCards { get; } = [];
    public ObservableCollection<ResolvedGroupViewModel> ResolvedGroups { get; } = [];

    public static MainWindowViewModel CreateDefault()
    {
        var root = ResolveWorkspaceRoot();
        var databasePath = Path.Combine(root, "AwingIoT.db");
        var reviewFilePath = Path.Combine(root, "TestResults", "resolved-result-reviews.json");
        var feedbackFilePath = Path.Combine(root, "TestResults", "feedback-notes.json");

        var repository = new EnvironmentControlConfigurationRepository();
        var configuration = repository.Load(databasePath);

        return new MainWindowViewModel(configuration, databasePath, reviewFilePath, feedbackFilePath);
    }

    public void ResetScenario()
    {
        EnvironmentInput.Load(EnvironmentControlScenarioFactory.CreateDefault(_configuration));
        ApplyDefaultTestOverrides(EnvironmentInput);
        RefreshComputation();
    }

    public void RefreshComputation()
    {
        var scenario = EnvironmentInput.ToScenario();
        var result = _computationService.Compute(_configuration, scenario);

        Summary =
            $"数据库日龄 {_configuration.Breeding.DayAge}，测试日龄 {scenario.EffectiveDayAge(_configuration)}，" +
            $"数据库存栏 {_configuration.Breeding.CurrentQuantity}，测试存栏 {scenario.EffectiveCurrentQuantity(_configuration)}";

        UpdateHeaderSummary();
        Replace(ResolvedGroups, BuildResolvedGroups(result));
    }

    private void OnSimulationInputPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ScenarioInputViewModel.DayAge)
            or nameof(ScenarioInputViewModel.CurrentQuantity)
            or nameof(ScenarioInputViewModel.DayAgeValue)
            or nameof(ScenarioInputViewModel.CurrentQuantityValue))
        {
            UpdateHeaderSummary();
        }
    }

    private void UpdateHeaderSummary()
    {
        var scenario = SimulationWorkbench.SimulationInput.ToScenario();
        Summary =
            $"数据库日龄 {_configuration.Breeding.DayAge}，测试日龄 {scenario.EffectiveDayAge(_configuration)}，" +
            $"数据库存栏 {_configuration.Breeding.CurrentQuantity}，测试存栏 {scenario.EffectiveCurrentQuantity(_configuration)}";
    }

    private static void ApplyDefaultTestOverrides(ScenarioInputViewModel input)
    {
        input.CurrentQuantity = 40000;
    }

    public void SaveFeedback()
    {
        _feedbackStore.Save(new FeedbackNoteDocument
        {
            Content = FeedbackText,
            UpdatedAt = DateTimeOffset.Now
        });

        FeedbackStatus = $"已保存反馈 ({DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}) - {FeedbackFilePath}";
    }

    public void RefreshVentilationCurveTest() =>
        UpdateCurveSelectionTest(
            VentilationCurveTest,
            VentilationCurveTest.DayAge,
            dayAge => _computationService.ResolveVentilationCurve(_configuration, dayAge, VentilationCurveTest.SelectionMode),
            entry => entry is null
                ? []
                :
                [
                    new CurveTestResultRowViewModel("命中日龄", entry.DayAge.ToString()),
                    new CurveTestResultRowViewModel("过渡最小风量", entry.TranVentMinValue.ToString()),
                    new CurveTestResultRowViewModel("过渡最大风量", entry.TranVentMaxValue.ToString()),
                    new CurveTestResultRowViewModel("最大值限制", entry.MaxValueLimit.ToString()),
                    new CurveTestResultRowViewModel("纵向档位限制", entry.LongVentLevelLimit.ToString())
                ]);

    public void RefreshRespiratoryCurveTest()
    {
        if (RespiratoryCurveTest.DayAge is null || !TryParseOutdoorTemperature(RespiratoryCurveTest.OutdoorTemperatureText, out var outdoorTemperature))
        {
            RespiratoryCurveTest.Summary = "请输入测试日龄和室外温度。";
            Replace(RespiratoryCurveTest.ResultRows, []);
            return;
        }

        var curve = _computationService.ResolveRespiratoryCurve(
            _configuration,
            RespiratoryCurveTest.DayAge.Value,
            RespiratoryCurveTest.SelectionMode);
        var point = _computationService.ResolveRespiratoryPoint(
            _configuration,
            RespiratoryCurveTest.DayAge.Value,
            outdoorTemperature,
            RespiratoryCurveTest.SelectionMode);

        if (curve is null || point is null)
        {
            RespiratoryCurveTest.Summary = "未找到可用的呼吸量测试结果。";
            Replace(RespiratoryCurveTest.ResultRows, []);
            return;
        }

        RespiratoryCurveTest.Summary =
            $"测试日龄 {RespiratoryCurveTest.DayAge.Value} 先按策略 {GetSelectionModeLabel(RespiratoryCurveTest.SelectionMode)} 解析呼吸量日龄曲线，再按室外温度 {FormatScalar(outdoorTemperature)} 计算目标呼吸量。";

        Replace(
            RespiratoryCurveTest.ResultRows,
            [
                new CurveTestResultRowViewModel("解析日龄", curve.DayAge.ToString()),
                new CurveTestResultRowViewModel("测试室外温度", FormatScalar(outdoorTemperature)),
                new CurveTestResultRowViewModel("解析室外温度点", point.OutdoorTemp.ToString()),
                new CurveTestResultRowViewModel("目标呼吸量", FormatScalar(point.TargetValue))
            ]);
    }

    public void RefreshTemperatureCurveTest() =>
        UpdateCurveSelectionTest(
            TemperatureCurveTest,
            TemperatureCurveTest.DayAge,
            dayAge => _computationService.ResolveTemperatureCurve(_configuration, dayAge, TemperatureCurveTest.SelectionMode),
            entry => entry is null
                ? []
                :
                [
                    new CurveTestResultRowViewModel("命中日龄", entry.DayAge.ToString()),
                    new CurveTestResultRowViewModel("目标温度", FormatScalar(entry.TargetTemperature)),
                    new CurveTestResultRowViewModel("舒适温差", FormatScalar(entry.ComfortTemperatureDeviation)),
                    new CurveTestResultRowViewModel("低温报警偏差", FormatScalar(entry.LowAlarmTemperatureDeviation)),
                    new CurveTestResultRowViewModel("高温报警偏差", FormatScalar(entry.UpperAlarmTemperatureDeviation)),
                    new CurveTestResultRowViewModel("纵向高温报警偏差", FormatScalar(entry.LongUpperAlarmTemperatureDeviation)),
                    new CurveTestResultRowViewModel("开始加热偏差", FormatScalar(entry.StartHeatingTemperatureDeviation)),
                    new CurveTestResultRowViewModel("开始纵向偏差", FormatScalar(entry.StartLongWindTemperatureDeviation)),
                    new CurveTestResultRowViewModel("开始制冷偏差", FormatScalar(entry.StartRefrigerationTemperatureDeviation))
                ]);

    public void RefreshWeatherCurveTest() =>
        UpdateCurveSelectionTest(
            WeatherCurveTest,
            WeatherCurveTest.DayAge,
            dayAge => _computationService.ResolveWeatherCurve(_configuration, dayAge, WeatherCurveTest.SelectionMode),
            entry => entry is null
                ? []
                :
                [
                    new CurveTestResultRowViewModel("命中日龄", entry.DayAge.ToString()),
                    new CurveTestResultRowViewModel("湿热补偿", FormatScalar(entry.HumidityHeatCompCoefficient)),
                    new CurveTestResultRowViewModel("风冷补偿", FormatScalar(entry.AirCoolingCompCoefficient)),
                    new CurveTestResultRowViewModel("CO2上限", entry.CO2UpperLimit.ToString()),
                    new CurveTestResultRowViewModel("CO2下限", entry.CO2LowerLimit.ToString()),
                    new CurveTestResultRowViewModel("NH3上限", entry.NH3UpperLimit.ToString()),
                    new CurveTestResultRowViewModel("热应激指数", FormatScalar(entry.HeatStressIndex)),
                    new CurveTestResultRowViewModel("目标湿度", FormatScalar(entry.TargetHumidity))
                ]);

    public void RefreshWeightCurveTest() =>
        UpdateCurveSelectionTest(
            WeightCurveTest,
            WeightCurveTest.DayAge,
            dayAge => _computationService.ResolveWeightCurve(_configuration, dayAge, WeightCurveTest.SelectionMode),
            entry => entry is null
                ? []
                :
                [
                    new CurveTestResultRowViewModel("命中日龄", entry.DayAge.ToString()),
                    new CurveTestResultRowViewModel("体重", FormatScalar(entry.Weight))
                ]);

    private static IReadOnlyList<BusinessGroupViewModel> BuildParameterGroups(EnvironmentControlConfiguration configuration) =>
    [
        CreateGroup("Breeding", "养殖基础信息", configuration.Breeding, "Breeding"),
        CreateGroup("Strategy", "通风策略", configuration.Ventilation.Strategy, "Ventilation.Strategy"),
        CreateGroup("NegativePressure", "负压控制", configuration.Ventilation.NegativePressure, "Ventilation.NegativePressure"),
        CreateGroup("Dehumidification", "除湿控制", configuration.Ventilation.Dehumidification, "Ventilation.Dehumidification"),
        CreateGroup("Rectification", "修正量配置", configuration.Ventilation.Rectification, "Ventilation.Rectification")
    ];

    private static IReadOnlyList<GasRuleRowViewModel> BuildGasRuleRows(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.GasRules
            .Select((item, index) => new GasRuleRowViewModel(
                item.GasType ?? string.Empty,
                item.StartDayAge.ToString(),
                item.StopDayAge.ToString(),
                item.StartTime ?? string.Empty,
                item.StopTime ?? string.Empty,
                FormatNullableScalar(item.UpperLimitDeviation),
                item.ExceedUpperLimitAirVolumeAdd.ToString(),
                FormatNullableScalar(item.LowerLimitDeviation),
                FormatNullableScalar(item.UnderUpperLimitAirVolumeReduce),
                FormatNullableScalar(item.NormallyOpen),
                $"Ventilation.GasRules[{index}]",
                $"GasConfig[{index}]"))
            .ToList();

    private static IReadOnlyList<DayAgeVentilationRowViewModel> BuildDayAgeVentilationRows(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.DayAgeVentilationCurves
            .Select((item, index) => new DayAgeVentilationRowViewModel(
                item.DayAge.ToString(),
                item.TranVentMinValue.ToString(),
                item.TranVentMaxValue.ToString(),
                item.MaxValueLimit.ToString(),
                item.LongVentLevelLimit.ToString(),
                $"Ventilation.DayAgeVentilationCurves[{index}]",
                $"DayAgeVentilationCurve[{index}]"))
            .ToList();

    private static IReadOnlyList<DayAgeRespiratoryRowViewModel> BuildDayAgeRespiratoryRows(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.DayAgeRespiratoryCurves
            .SelectMany((curve, curveIndex) => curve.Points.Select((point, pointIndex) => new DayAgeRespiratoryRowViewModel(
                curve.DayAge.ToString(),
                point.OutdoorTemp.ToString(),
                FormatNullableScalar(point.TargetValue),
                $"Ventilation.DayAgeRespiratoryCurves[{curveIndex}].Points[{pointIndex}]",
                $"DayAgeRespiratoryCapacityCurve[{curveIndex}].List[{pointIndex}]")))
            .ToList();

    private static IReadOnlyList<DayAgeTemperatureRowViewModel> BuildDayAgeTemperatureRows(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.DayAgeTemperatureCurves
            .Select((item, index) => new DayAgeTemperatureRowViewModel(
                item.DayAge.ToString(),
                FormatNullableScalar(item.TargetTemperature),
                FormatNullableScalar(item.ComfortTemperatureDeviation),
                FormatNullableScalar(item.LowAlarmTemperatureDeviation),
                FormatNullableScalar(item.UpperAlarmTemperatureDeviation),
                FormatNullableScalar(item.LongUpperAlarmTemperatureDeviation),
                FormatNullableScalar(item.StartHeatingTemperatureDeviation),
                FormatNullableScalar(item.StartLongWindTemperatureDeviation),
                FormatNullableScalar(item.StartRefrigerationTemperatureDeviation),
                $"Ventilation.DayAgeTemperatureCurves[{index}]",
                $"DayAgeTemperatureCurve[{index}]"))
            .ToList();

    private static IReadOnlyList<DayAgeWeatherRowViewModel> BuildDayAgeWeatherRows(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.DayAgeWeatherCurves
            .Select((item, index) => new DayAgeWeatherRowViewModel(
                item.DayAge.ToString(),
                FormatNullableScalar(item.HumidityHeatCompCoefficient),
                FormatNullableScalar(item.AirCoolingCompCoefficient),
                item.CO2UpperLimit.ToString(),
                item.CO2LowerLimit.ToString(),
                item.NH3UpperLimit.ToString(),
                FormatNullableScalar(item.HeatStressIndex),
                FormatNullableScalar(item.TargetHumidity),
                $"Ventilation.DayAgeWeatherCurves[{index}]",
                $"DayAgeWeatherCurve[{index}]"))
            .ToList();

    private static IReadOnlyList<DayAgeWeightRowViewModel> BuildDayAgeWeightRows(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.DayAgeWeightCurves
            .Select((item, index) => new DayAgeWeightRowViewModel(
                item.DayAge.ToString(),
                FormatNullableScalar(item.Weight),
                $"Ventilation.DayAgeWeightCurves[{index}]",
                $"DayAgeWeightCurve[{index}]"))
            .ToList();

    private void InitializeCurveTests(EnvironmentControlConfiguration configuration)
    {
        var defaultDayAge = configuration.Breeding.DayAge;

        VentilationCurveTest.DayAge = defaultDayAge;
        VentilationCurveTest.SelectionMode = DayAgeSelectionMode.LinearInterpolation;
        TemperatureCurveTest.DayAge = defaultDayAge;
        TemperatureCurveTest.SelectionMode = DayAgeSelectionMode.LinearInterpolation;
        WeatherCurveTest.DayAge = defaultDayAge;
        WeatherCurveTest.SelectionMode = DayAgeSelectionMode.LinearInterpolation;
        WeightCurveTest.DayAge = defaultDayAge;
        WeightCurveTest.SelectionMode = DayAgeSelectionMode.LinearInterpolation;
        RespiratoryCurveTest.DayAge = defaultDayAge;
        RespiratoryCurveTest.OutdoorTemperatureText = "20";
        RespiratoryCurveTest.SelectionMode = DayAgeSelectionMode.LinearInterpolation;

        RefreshVentilationCurveTest();
        RefreshRespiratoryCurveTest();
        RefreshTemperatureCurveTest();
        RefreshWeatherCurveTest();
        RefreshWeightCurveTest();
    }

    private void UpdateCurveSelectionTest<T>(
        CurveSelectionTestViewModel test,
        int? dayAge,
        Func<int, T?> resolver,
        Func<T?, IReadOnlyList<CurveTestResultRowViewModel>> resultFactory)
        where T : class
    {
        if (dayAge is null)
        {
            test.Summary = "请输入测试日龄。";
            Replace(test.ResultRows, []);
            return;
        }

        var entry = resolver(dayAge.Value);
        if (entry is null)
        {
            test.Summary = "未找到可用测试结果。";
            Replace(test.ResultRows, []);
            return;
        }

        test.Summary = $"测试日龄 {dayAge.Value} 按策略 {GetSelectionModeLabel(test.SelectionMode)} 计算完成。";
        Replace(test.ResultRows, resultFactory(entry));
    }

    private static string GetSelectionModeLabel(DayAgeSelectionMode mode) =>
        mode switch
        {
            DayAgeSelectionMode.Nearest => "就近",
            DayAgeSelectionMode.MaxBelowOrEqual => "小于等于取最大",
            DayAgeSelectionMode.MinAboveOrEqual => "大于等于取最小",
            DayAgeSelectionMode.LinearInterpolation => "线性插值",
            _ => mode.ToString()
        };

    private static bool TryParseOutdoorTemperature(string? text, out double value) =>
        double.TryParse(text, out value);

    private static IReadOnlyList<VentilationLevelCardViewModel> BuildTransitionalLevelCards(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.TransitionalLevels
            .Select((item, index) => new VentilationLevelCardViewModel(
                item.LevelName ?? $"过渡档位 {index + 1}",
                $"排序 {item.Sort}，最小开启时长 {item.MinOpenDuration} 秒",
                [
                    CreateScalarRow("TransitionalLevels", $"Ventilation.TransitionalLevels[{index}].LevelName", $"Items[{index}].LevelName", item.LevelName),
                    CreateScalarRow("TransitionalLevels", $"Ventilation.TransitionalLevels[{index}].Sort", $"Items[{index}].Sort", item.Sort),
                    CreateScalarRow("TransitionalLevels", $"Ventilation.TransitionalLevels[{index}].AirVolume", $"Items[{index}].AirVolume", string.Join(" / ", item.AirVolume)),
                    CreateScalarRow("TransitionalLevels", $"Ventilation.TransitionalLevels[{index}].MinOpenDuration", $"Items[{index}].MinOpenDuration", item.MinOpenDuration)
                ],
                item.FanUnitList.Select((fan, fanIndex) => new FixedFanRowViewModel(
                    fan.Name ?? string.Empty,
                    fan.TotalAirVolume.ToString(),
                    fan.OperatingMode ?? string.Empty,
                    $"Ventilation.TransitionalLevels[{index}].FanUnitList[{fanIndex}]",
                    $"TransitionalVentilationLevelConfig[{index}].FanUnitList[{fanIndex}]")).ToList(),
                item.VariableFanUnitList.Select((fan, fanIndex) => new VariableFanRowViewModel(
                    fan.Name ?? string.Empty,
                    fan.ModelName ?? string.Empty,
                    fan.OpenFrequency.ToString(),
                    $"Ventilation.TransitionalLevels[{index}].VariableFanUnitList[{fanIndex}]",
                    $"TransitionalVentilationLevelConfig[{index}].VariableFanUnitList[{fanIndex}]")).ToList()))
            .ToList();

    private static IReadOnlyList<VentilationLevelCardViewModel> BuildLongitudinalLevelCards(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.LongitudinalLevels
            .Select((item, index) => new VentilationLevelCardViewModel(
                item.LevelName ?? $"纵向档位 {index + 1}",
                $"档位风量 {item.LevelAirVolume}，启动温差 {FormatNullableScalar(item.StartTempDeviation)}",
                [
                    CreateScalarRow("LongitudinalLevels", $"Ventilation.LongitudinalLevels[{index}].LevelName", $"Items[{index}].LevelName", item.LevelName),
                    CreateScalarRow("LongitudinalLevels", $"Ventilation.LongitudinalLevels[{index}].LevelAirVolume", $"Items[{index}].LevelAirVolume", item.LevelAirVolume),
                    CreateScalarRow("LongitudinalLevels", $"Ventilation.LongitudinalLevels[{index}].StartTempDeviation", $"Items[{index}].StartTempDeviation", item.StartTempDeviation)
                ],
                item.VenFanUnitList.Select((fan, fanIndex) => new FixedFanRowViewModel(
                    fan.Name ?? string.Empty,
                    fan.TotalAirVolume.ToString(),
                    fan.OperatingMode ?? string.Empty,
                    $"Ventilation.LongitudinalLevels[{index}].VenFanUnitList[{fanIndex}]",
                    $"LongitudinalVentilationConfig[{index}].VenFanUnitList[{fanIndex}]")).ToList(),
                item.VariableFanUnitList.Select((fan, fanIndex) => new VariableFanRowViewModel(
                    fan.Name ?? string.Empty,
                    fan.ModelName ?? string.Empty,
                    fan.OpenFrequency.ToString(),
                    $"Ventilation.LongitudinalLevels[{index}].VariableFanUnitList[{fanIndex}]",
                    $"LongitudinalVentilationConfig[{index}].VariableFanUnitList[{fanIndex}]")).ToList()))
            .ToList();

    private static IReadOnlyList<FanUnitGroupCardViewModel> BuildFanUnitGroupCards(EnvironmentControlConfiguration configuration) =>
        configuration.FanUnitSettings
            .Select((item, index) => new FanUnitGroupCardViewModel(
                item.Name ?? $"风机组 {index + 1}",
                $"总风量 {item.TotalAirVolume}，槽位数 {item.FanSettings.Count}",
                [
                    CreateScalarRow("FanUnitSettings", $"FanUnitSettings[{index}].Name", $"Items[{index}].Name", item.Name),
                    CreateScalarRow("FanUnitSettings", $"FanUnitSettings[{index}].TotalAirVolume", $"Items[{index}].TotalAirVolume", item.TotalAirVolume)
                ],
                item.FanSettings.Select((slot, slotIndex) => new FanSettingRowViewModel(
                    slot.Name ?? string.Empty,
                    slot.FanInfo?.Code ?? string.Empty,
                    slot.FanInfo?.Name ?? string.Empty,
                    slot.FanInfo?.AirVolume.ToString() ?? string.Empty,
                    $"FanUnitSettings[{index}].FanSettings[{slotIndex}]",
                    $"FanUnitSettingsConfig[{index}].FanSettings[{slotIndex}]")).ToList()))
            .ToList();

    private static IReadOnlyList<BusinessPropertyRowViewModel> BuildStirringFanOverviewRows(StirringFanBusinessConfiguration configuration) =>
    [
        CreateScalarRow("StirringFan", "StirringFan.MinRunTime", "MinRunTime", configuration.MinRunTime)
    ];

    private static IReadOnlyList<StructuredCardViewModel> BuildStirringFanCards(StirringFanBusinessConfiguration configuration) =>
        configuration.Fans
            .Select((item, index) => CreateCard(
                "StirringFan",
                item.Equipment ?? $"搅拌风机 {index + 1}",
                $"转速范围 {item.MinSpeed}-{item.MaxSpeed}，启停日龄 {item.StartDayAge}-{item.StopDayAge}",
                item,
                $"StirringFan.Fans[{index}]",
                $"Fans[{index}]"))
            .ToList();

    #if false
    private static string BuildPlanningSummary(VentilationPlanningResult result) =>
        $"当前模式 {result.Decision.Mode}，目标档位 {result.Decision.TargetLevel ?? "null"}，最终需求风量 {FormatNullableScalar(result.Decision.FinalDemandAirVolume)}，" +
        $"发布计划版本 {result.PublishedPlan.PlanRevision}，周期数 {result.PublishedPlan.Cycles.Count}，冻结提前量 {result.PublishedPlan.FreezeLeadTime.TotalSeconds:0}s";

    private static IReadOnlyList<PlanningRowViewModel> BuildPlanningDecisionRows(VentilationPlanningResult result) =>
    [
        new("当前时间", FormatScalar(result.Snapshot.Timestamp)),
        new("当前日龄", result.Context.DayAge.ToString()),
        new("当前存栏", result.Context.CurrentQuantity.ToString()),
        new("通风模式", result.Decision.Mode.ToString()),
        new("执行阶段", result.Decision.ExecutionPhase.ToString()),
        new("目标档位", result.Decision.TargetLevel ?? string.Empty),
        new("基础风量", FormatNullableScalar(result.Decision.BaseAirVolume)),
        new("修正后风量", FormatNullableScalar(result.Decision.CorrectedAirVolume)),
        new("最终需求风量", FormatNullableScalar(result.Decision.FinalDemandAirVolume)),
        new("计划风量", FormatNullableScalar(result.Decision.ExecutionTarget.PlannedAirVolume)),
        new("变频频率", result.Decision.ExecutionTarget.VariableFanFrequency.ToString()),
        new("风机开启时长(秒)", result.Decision.ExecutionTarget.FanOpenDurationSeconds.ToString()),
        new("交替数量", result.Decision.ExecutionTarget.AlternateRunCount.ToString()),
        new("小窗开度", $"{result.Decision.ExecutionTarget.AirInletOpeningPercent:0.##}%"),
        new("触发规则", result.Decision.TriggeredRules.Count == 0 ? "(none)" : string.Join(", ", result.Decision.TriggeredRules)),
        new("决策说明", result.Decision.Reason)
    ];

    private static IReadOnlyList<CyclePlanRowViewModel> BuildCyclePlanRows(VentilationPlan plan) =>
        plan.Cycles
            .OrderBy(item => item.CycleSequence)
            .Select(item => new CyclePlanRowViewModel(
                item.CycleSequence.ToString(),
                item.IsFrozen ? "true" : "false",
                FormatScalar(item.StartTime),
                FormatScalar(item.EndTime),
                item.Mode.ToString(),
                item.Level ?? string.Empty,
                FormatNullableScalar(item.TargetAirVolume),
                FormatNullableScalar(item.PlannedAirVolume),
                item.VariableFanFrequency.ToString(),
                item.FanOpenDurationSeconds.ToString(),
                item.AlternateRunCount.ToString(),
                $"{item.AirInletOpeningPercent:0.##}%"))
            .ToList();

    private static IReadOnlyList<CommandTimelineRowViewModel> BuildCommandTimelineRows(VentilationPlan plan) =>
        plan.Cycles
            .SelectMany(cycle => cycle.Commands.Select(command => new CommandTimelineRowViewModel(
                cycle.CycleSequence.ToString(),
                FormatScalar(command.Timestamp),
                command.EquipmentType.ToString(),
                command.EquipmentId,
                command.CommandType.ToString(),
                command.Value is null ? string.Empty : FormatScalar(command.Value),
                command.Unit ?? string.Empty,
                command.Reason ?? string.Empty)))
            .OrderBy(item => item.Timestamp)
            .ThenBy(item => item.CycleSequence)
            .ToList();

    #endif
    private IReadOnlyList<ResolvedGroupViewModel> BuildResolvedGroups(EnvironmentControlComputationResult computation)
    {
        var scenarioKey = BuildScenarioKey(computation.Scenario, _configuration);
        var scenarioSummary = BuildScenarioSummary(computation.Scenario, _configuration);
        var scenarioReview = GetOrCreateScenarioReview(scenarioKey, scenarioSummary);

        return computation.Values
            .GroupBy(item => item.Category)
            .Select(group => new ResolvedGroupViewModel(
                group.Key,
                group.Select(item =>
                {
                    var rowReview = GetOrCreateRowReview(scenarioReview, item);
                    return new ResolvedValueRowViewModel(
                        item.Key,
                        item.Name,
                        item.Value,
                        BuildResolvedValueItemRows(item),
                        item.Unit ?? string.Empty,
                        item.Formula,
                        item.Source,
                        item.FunctionName,
                        item.Notes ?? string.Empty,
                        rowReview.IsVerified,
                        rowReview.Comment,
                        (isVerified, comment) => SaveRowReview(scenarioReview, rowReview, item, isVerified, comment));
                }).ToList()))
            .ToList();
    }

    private static IReadOnlyList<ResolvedValueItemRowViewModel> BuildResolvedValueItemRows(ResolvedValueDescriptor descriptor)
    {
        var groupKey = descriptor.Key switch
        {
            "matched.temperatureCurve" => "DayAgeTemperatureCurves",
            "matched.weatherCurve" => "DayAgeWeatherCurves",
            "matched.ventilationCurve" => "DayAgeVentilationCurves",
            "matched.respiratoryCurve" => "DayAgeRespiratoryCurves",
            "matched.weightCurve" => "DayAgeWeightCurves",
            _ => null
        };

        return descriptor.ValueItems
            .Select(item =>
            {
                var normalizedPath = NormalizeResolvedValueItemPath(descriptor.Key, item.Name);
                var metadata = groupKey is null
                    ? new BusinessMetadata(normalizedPath, normalizedPath)
                    : BusinessMetadataCatalog.GetMetadata(groupKey, normalizedPath);

                return new ResolvedValueItemRowViewModel(
                    metadata.BusinessMeaning,
                    ExtractFieldName(normalizedPath),
                    item.Value);
            })
            .ToList();
    }

    private ResolvedScenarioReview GetOrCreateScenarioReview(string scenarioKey, string scenarioSummary)
    {
        var existing = _reviewDocument.Scenarios.FirstOrDefault(item => item.ScenarioKey == scenarioKey);
        if (existing is not null)
        {
            existing.ScenarioSummary = scenarioSummary;
            return existing;
        }

        var created = new ResolvedScenarioReview
        {
            ScenarioKey = scenarioKey,
            ScenarioSummary = scenarioSummary,
            UpdatedAt = DateTimeOffset.Now
        };

        _reviewDocument.Scenarios.Add(created);
        SaveReviewDocument($"已创建测试场景记录: {scenarioSummary}");
        return created;
    }

    private ResolvedRowReview GetOrCreateRowReview(ResolvedScenarioReview scenarioReview, ResolvedValueDescriptor descriptor)
    {
        var existing = scenarioReview.Rows.FirstOrDefault(item => item.ResultKey == descriptor.Key);
        if (existing is not null)
        {
            existing.Category = descriptor.Category;
            existing.Name = descriptor.Name;
            existing.Value = descriptor.Value;
            existing.Unit = descriptor.Unit ?? string.Empty;
            return existing;
        }

        var created = new ResolvedRowReview
        {
            ResultKey = descriptor.Key,
            Category = descriptor.Category,
            Name = descriptor.Name,
            Value = descriptor.Value,
            Unit = descriptor.Unit ?? string.Empty,
            UpdatedAt = DateTimeOffset.Now
        };

        scenarioReview.Rows.Add(created);
        return created;
    }

    private void SaveRowReview(
        ResolvedScenarioReview scenarioReview,
        ResolvedRowReview rowReview,
        ResolvedValueDescriptor descriptor,
        bool isVerified,
        string comment)
    {
        rowReview.Category = descriptor.Category;
        rowReview.Name = descriptor.Name;
        rowReview.Value = descriptor.Value;
        rowReview.Unit = descriptor.Unit ?? string.Empty;
        rowReview.IsVerified = isVerified;
        rowReview.Comment = comment;
        rowReview.UpdatedAt = DateTimeOffset.Now;
        scenarioReview.UpdatedAt = rowReview.UpdatedAt;

        SaveReviewDocument($"已自动保存测试结果: {descriptor.Name}");
    }

    private void SaveReviewDocument(string message)
    {
        _reviewStore.Save(_reviewDocument);
        ReviewStatus = $"{message} ({DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}) - {ReviewFilePath}";
    }

    private static string BuildScenarioKey(EnvironmentControlScenario scenario, EnvironmentControlConfiguration configuration) =>
        string.Join("|",
            scenario.EffectiveDayAge(configuration),
            scenario.EffectiveCurrentQuantity(configuration),
            FormatScenarioNumber(scenario.OutdoorTemperature),
            FormatScenarioNumber(scenario.IndoorAverageTemperature),
            FormatScenarioNumber(scenario.IndoorHumidity),
            scenario.CO2?.ToString() ?? "null",
            scenario.NH3?.ToString() ?? "null",
            FormatScenarioNumber(scenario.Pressure),
            scenario.IsDaytime,
            scenario.HeatingActive,
            scenario.AllowDehumidification,
            scenario.AllowLongitudinalVentilation,
            scenario.WetCurtainActive);

    private static string BuildScenarioSummary(EnvironmentControlScenario scenario, EnvironmentControlConfiguration configuration) =>
        $"日龄={scenario.EffectiveDayAge(configuration)}, 存栏={scenario.EffectiveCurrentQuantity(configuration)}, 室外温度={FormatScenarioNumber(scenario.OutdoorTemperature)}, 舍内均温={FormatScenarioNumber(scenario.IndoorAverageTemperature)}, 湿度={FormatScenarioNumber(scenario.IndoorHumidity)}, CO2={scenario.CO2?.ToString() ?? "null"}, NH3={scenario.NH3?.ToString() ?? "null"}";

    private static string FormatScenarioNumber(object? value) =>
        value switch
        {
            double number => number.ToString("0.###"),
            float number => number.ToString("0.###"),
            decimal number => number.ToString("0.###"),
            null => "null",
            _ => value.ToString() ?? "null"
        };

    private static string NormalizeResolvedValueItemPath(string descriptorKey, string path) =>
        descriptorKey switch
        {
            _ => path
        };

    private static string ExtractFieldName(string path)
    {
        var segment = path.Split('.').LastOrDefault() ?? path;
        var bracketIndex = segment.IndexOf('[');
        return bracketIndex >= 0 ? segment[..bracketIndex] : segment;
    }

    private static StructuredCardViewModel CreateCard(
        string groupKey,
        string header,
        string summary,
        object? value,
        string structureRootPath,
        string relativePath) =>
        new(header, summary, FlattenObject(groupKey, value, structureRootPath, relativePath));

    private static BusinessGroupViewModel CreateGroup(string key, string title, object? value, string structureRootPath) =>
        new(key, title, FlattenObject(key, value, structureRootPath, null));

    private static BusinessPropertyRowViewModel CreateScalarRow(string groupKey, string structurePath, string relativePath, object? value)
    {
        var metadata = BusinessMetadataCatalog.GetMetadata(groupKey, relativePath);
        return new BusinessPropertyRowViewModel(
            metadata.BusinessMeaning,
            structurePath,
            metadata.DatabaseLocation,
            value is null ? "null" : FormatScalar(value));
    }

    private static List<BusinessPropertyRowViewModel> FlattenObject(string groupKey, object? value, string structureRootPath, string? relativePath)
    {
        var rows = new List<BusinessPropertyRowViewModel>();
        FlattenInto(rows, groupKey, value, structureRootPath, relativePath);
        return rows;
    }

    private static void FlattenInto(ICollection<BusinessPropertyRowViewModel> rows, string groupKey, object? value, string structurePath, string? relativePath)
    {
        if (value is null)
        {
            var metadata = BusinessMetadataCatalog.GetMetadata(groupKey, relativePath ?? "(empty)");
            rows.Add(new BusinessPropertyRowViewModel(metadata.BusinessMeaning, structurePath, metadata.DatabaseLocation, "null"));
            return;
        }

        var type = value.GetType();
        if (IsScalar(type))
        {
            var metadata = BusinessMetadataCatalog.GetMetadata(groupKey, relativePath ?? type.Name);
            rows.Add(new BusinessPropertyRowViewModel(metadata.BusinessMeaning, structurePath, metadata.DatabaseLocation, FormatScalar(value)));
            return;
        }

        if (value is IEnumerable enumerable and not string)
        {
            var index = 0;
            var hasItem = false;
            foreach (var item in enumerable)
            {
                hasItem = true;
                var nextStructurePath = $"{structurePath}[{index}]";
                var nextRelativePath = string.IsNullOrWhiteSpace(relativePath) ? $"Items[{index}]" : $"{relativePath}[{index}]";
                FlattenInto(rows, groupKey, item, nextStructurePath, nextRelativePath);
                index++;
            }

            if (!hasItem)
            {
                var emptyRelativePath = string.IsNullOrWhiteSpace(relativePath) ? "Items[]" : $"{relativePath}[]";
                var metadata = BusinessMetadataCatalog.GetMetadata(groupKey, emptyRelativePath);
                rows.Add(new BusinessPropertyRowViewModel(metadata.BusinessMeaning, structurePath, metadata.DatabaseLocation, "[]"));
            }

            return;
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var nextStructurePath = $"{structurePath}.{property.Name}";
            var nextRelativePath = string.IsNullOrWhiteSpace(relativePath) ? property.Name : $"{relativePath}.{property.Name}";
            FlattenInto(rows, groupKey, property.GetValue(value), nextStructurePath, nextRelativePath);
        }
    }

    private static bool IsScalar(Type type)
    {
        var actualType = Nullable.GetUnderlyingType(type) ?? type;
        return actualType.IsPrimitive
            || actualType.IsEnum
            || actualType == typeof(string)
            || actualType == typeof(decimal)
            || actualType == typeof(double)
            || actualType == typeof(float)
            || actualType == typeof(DateTime)
            || actualType == typeof(DateTimeOffset)
            || actualType == typeof(TimeSpan);
    }

    private static string FormatScalar(object value) =>
        value switch
        {
            DateTimeOffset dto => dto.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss"),
            double number => number.ToString("0.###"),
            float number => number.ToString("0.###"),
            decimal number => number.ToString("0.###"),
            bool flag => flag ? "true" : "false",
            _ => value.ToString() ?? string.Empty
        };

    private static string FormatNullableScalar(object? value) => value is null ? string.Empty : FormatScalar(value);

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> values)
    {
        target.Clear();
        foreach (var value in values)
        {
            target.Add(value);
        }
    }

    private static string ResolveWorkspaceRoot()
    {
        var candidates = new[]
        {
            Path.GetDirectoryName(Environment.ProcessPath ?? string.Empty),
            Environment.CurrentDirectory,
            AppContext.BaseDirectory
        }
        .Where(path => !string.IsNullOrWhiteSpace(path))
        .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in candidates)
        {
            var resolved = ResolveWorkspaceRootFrom(candidate!);
            if (resolved is not null)
            {
                return resolved;
            }
        }

        throw new DirectoryNotFoundException(
            $"Unable to locate LiteDB database. Checked executable directory, current directory, and AppContext.BaseDirectory. ExecutableDirectory={Path.GetDirectoryName(Environment.ProcessPath ?? string.Empty)}, CurrentDirectory={Environment.CurrentDirectory}, AppContext.BaseDirectory={AppContext.BaseDirectory}");
    }

    private static string? ResolveWorkspaceRootFrom(string current)
    {
        var directory = new DirectoryInfo(current);
        while (directory is not null)
        {
            var databasePath = Path.Combine(directory.FullName, "AwingIoT.db");
            if (File.Exists(databasePath))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return null;
    }
}

public sealed class ScenarioInputViewModel : ViewModelBase
{
    private int? _dayAge;
    private int? _currentQuantity;
    private double? _outdoorTemperature;
    private double? _indoorAverageTemperature;
    private double? _indoorHumidity;
    private int? _co2;
    private int? _nh3;
    private double? _windSpeed;
    private double? _pressure;
    private bool _isDaytime;
    private bool _heatingActive;
    private bool _allowDehumidification;
    private bool _allowLongitudinalVentilation;
    private bool _wetCurtainActive;

    public int? DayAge
    {
        get => _dayAge;
        set
        {
            if (SetProperty(ref _dayAge, value))
            {
                OnPropertyChanged(nameof(DayAgeValue));
            }
        }
    }

    public int? CurrentQuantity
    {
        get => _currentQuantity;
        set
        {
            if (SetProperty(ref _currentQuantity, value))
            {
                OnPropertyChanged(nameof(CurrentQuantityValue));
            }
        }
    }

    public double? OutdoorTemperature
    {
        get => _outdoorTemperature;
        set
        {
            if (SetProperty(ref _outdoorTemperature, value))
            {
                OnPropertyChanged(nameof(OutdoorTemperatureValue));
            }
        }
    }

    public double? IndoorAverageTemperature
    {
        get => _indoorAverageTemperature;
        set
        {
            if (SetProperty(ref _indoorAverageTemperature, value))
            {
                OnPropertyChanged(nameof(IndoorAverageTemperatureValue));
            }
        }
    }

    public double? IndoorHumidity
    {
        get => _indoorHumidity;
        set
        {
            if (SetProperty(ref _indoorHumidity, value))
            {
                OnPropertyChanged(nameof(IndoorHumidityValue));
            }
        }
    }

    public int? CO2
    {
        get => _co2;
        set
        {
            if (SetProperty(ref _co2, value))
            {
                OnPropertyChanged(nameof(CO2Value));
            }
        }
    }

    public int? NH3
    {
        get => _nh3;
        set
        {
            if (SetProperty(ref _nh3, value))
            {
                OnPropertyChanged(nameof(NH3Value));
            }
        }
    }

    public double? WindSpeed
    {
        get => _windSpeed;
        set
        {
            if (SetProperty(ref _windSpeed, value))
            {
                OnPropertyChanged(nameof(WindSpeedValue));
            }
        }
    }

    public double? Pressure
    {
        get => _pressure;
        set
        {
            if (SetProperty(ref _pressure, value))
            {
                OnPropertyChanged(nameof(PressureValue));
            }
        }
    }
    public bool IsDaytime { get => _isDaytime; set => SetProperty(ref _isDaytime, value); }
    public bool HeatingActive { get => _heatingActive; set => SetProperty(ref _heatingActive, value); }
    public bool AllowDehumidification { get => _allowDehumidification; set => SetProperty(ref _allowDehumidification, value); }
    public bool AllowLongitudinalVentilation { get => _allowLongitudinalVentilation; set => SetProperty(ref _allowLongitudinalVentilation, value); }
    public bool WetCurtainActive { get => _wetCurtainActive; set => SetProperty(ref _wetCurtainActive, value); }

    public double DayAgeValue
    {
        get => DayAge ?? 1;
        set => DayAge = Math.Max(1, (int)Math.Round(value, MidpointRounding.AwayFromZero));
    }

    public double CurrentQuantityValue
    {
        get => CurrentQuantity ?? 10000;
        set => CurrentQuantity = Math.Max(0, (int)Math.Round(value, MidpointRounding.AwayFromZero));
    }

    public double OutdoorTemperatureValue
    {
        get => OutdoorTemperature ?? 20;
        set => OutdoorTemperature = Math.Round(value, 1);
    }

    public double IndoorAverageTemperatureValue
    {
        get => IndoorAverageTemperature ?? 25;
        set => IndoorAverageTemperature = Math.Round(value, 1);
    }

    public double IndoorHumidityValue
    {
        get => IndoorHumidity ?? 70;
        set => IndoorHumidity = Math.Round(value, 1);
    }

    public double CO2Value
    {
        get => CO2 ?? 0;
        set => CO2 = Math.Max(0, (int)Math.Round(value, MidpointRounding.AwayFromZero));
    }

    public double NH3Value
    {
        get => NH3 ?? 0;
        set => NH3 = Math.Max(0, (int)Math.Round(value, MidpointRounding.AwayFromZero));
    }

    public double WindSpeedValue
    {
        get => WindSpeed ?? 0;
        set => WindSpeed = Math.Round(Math.Max(0, value), 1);
    }

    public double PressureValue
    {
        get => Pressure ?? 0;
        set => Pressure = Math.Round(value, 1);
    }

    public static ScenarioInputViewModel FromScenario(EnvironmentControlScenario scenario)
    {
        var viewModel = new ScenarioInputViewModel();
        viewModel.Load(scenario);
        return viewModel;
    }

    public void Load(EnvironmentControlScenario scenario)
    {
        DayAge = scenario.OverrideDayAge;
        CurrentQuantity = scenario.OverrideCurrentQuantity;
        OutdoorTemperature = scenario.OutdoorTemperature;
        IndoorAverageTemperature = scenario.IndoorAverageTemperature;
        IndoorHumidity = scenario.IndoorHumidity;
        CO2 = scenario.CO2;
        NH3 = scenario.NH3;
        WindSpeed = scenario.WindSpeed;
        Pressure = scenario.Pressure;
        IsDaytime = scenario.IsDaytime;
        HeatingActive = scenario.HeatingActive;
        AllowDehumidification = scenario.AllowDehumidification;
        AllowLongitudinalVentilation = scenario.AllowLongitudinalVentilation;
        WetCurtainActive = scenario.WetCurtainActive;
    }

    public EnvironmentControlScenario ToScenario() =>
        new()
        {
            OverrideDayAge = DayAge,
            OverrideCurrentQuantity = CurrentQuantity,
            OutdoorTemperature = OutdoorTemperature,
            IndoorAverageTemperature = IndoorAverageTemperature,
            IndoorHumidity = IndoorHumidity,
            CO2 = CO2,
            NH3 = NH3,
            WindSpeed = WindSpeed,
            Pressure = Pressure,
            IsDaytime = IsDaytime,
            HeatingActive = HeatingActive,
            AllowDehumidification = AllowDehumidification,
            AllowLongitudinalVentilation = AllowLongitudinalVentilation,
            WetCurtainActive = WetCurtainActive
        };
}

public sealed class BusinessGroupViewModel
{
    public BusinessGroupViewModel(string key, string title, IReadOnlyList<BusinessPropertyRowViewModel> rows)
    {
        Key = key;
        Title = title;
        Rows = new ObservableCollection<BusinessPropertyRowViewModel>(rows);
    }

    public string Key { get; }
    public string Title { get; }
    public string Header => $"{Title} ({Rows.Count})";
    public ObservableCollection<BusinessPropertyRowViewModel> Rows { get; }
}

public sealed class StructuredCardViewModel
{
    public StructuredCardViewModel(string header, string summary, IReadOnlyList<BusinessPropertyRowViewModel> rows)
    {
        Header = header;
        Summary = summary;
        Rows = new ObservableCollection<BusinessPropertyRowViewModel>(rows);
    }

    public string Header { get; }
    public string Summary { get; }
    public ObservableCollection<BusinessPropertyRowViewModel> Rows { get; }
}

public sealed class VentilationLevelCardViewModel
{
    public VentilationLevelCardViewModel(
        string header,
        string summary,
        IReadOnlyList<BusinessPropertyRowViewModel> overviewRows,
        IReadOnlyList<FixedFanRowViewModel> fixedFans,
        IReadOnlyList<VariableFanRowViewModel> variableFans)
    {
        Header = header;
        Summary = summary;
        OverviewRows = new ObservableCollection<BusinessPropertyRowViewModel>(overviewRows);
        FixedFans = new ObservableCollection<FixedFanRowViewModel>(fixedFans);
        VariableFans = new ObservableCollection<VariableFanRowViewModel>(variableFans);
    }

    public string Header { get; }
    public string Summary { get; }
    public ObservableCollection<BusinessPropertyRowViewModel> OverviewRows { get; }
    public ObservableCollection<FixedFanRowViewModel> FixedFans { get; }
    public ObservableCollection<VariableFanRowViewModel> VariableFans { get; }
}

public sealed class FanUnitGroupCardViewModel
{
    public FanUnitGroupCardViewModel(
        string header,
        string summary,
        IReadOnlyList<BusinessPropertyRowViewModel> overviewRows,
        IReadOnlyList<FanSettingRowViewModel> fanSettings)
    {
        Header = header;
        Summary = summary;
        OverviewRows = new ObservableCollection<BusinessPropertyRowViewModel>(overviewRows);
        FanSettings = new ObservableCollection<FanSettingRowViewModel>(fanSettings);
    }

    public string Header { get; }
    public string Summary { get; }
    public ObservableCollection<BusinessPropertyRowViewModel> OverviewRows { get; }
    public ObservableCollection<FanSettingRowViewModel> FanSettings { get; }
}

public sealed class ResolvedGroupViewModel
{
    public ResolvedGroupViewModel(string title, IReadOnlyList<ResolvedValueRowViewModel> rows)
    {
        Title = title;
        Rows = new ObservableCollection<ResolvedValueRowViewModel>(rows);
    }

    public string Title { get; }
    public string Header => $"{Title} ({Rows.Count})";
    public ObservableCollection<ResolvedValueRowViewModel> Rows { get; }
}

public sealed class CurveSelectionTestViewModel : ViewModelBase
{
    private int? _dayAge;
    private DayAgeSelectionMode _selectionMode = DayAgeSelectionMode.LinearInterpolation;
    private string _summary = string.Empty;

    public int? DayAge { get => _dayAge; set => SetProperty(ref _dayAge, value); }
    public DayAgeSelectionMode SelectionMode { get => _selectionMode; set => SetProperty(ref _selectionMode, value); }
    public string Summary { get => _summary; set => SetProperty(ref _summary, value); }
    public ObservableCollection<CurveTestResultRowViewModel> ResultRows { get; } = [];
}

public sealed class RespiratoryCurveSelectionTestViewModel : ViewModelBase
{
    private int? _dayAge;
    private string _outdoorTemperatureText = string.Empty;
    private DayAgeSelectionMode _selectionMode = DayAgeSelectionMode.LinearInterpolation;
    private string _summary = string.Empty;

    public int? DayAge { get => _dayAge; set => SetProperty(ref _dayAge, value); }
    public string OutdoorTemperatureText { get => _outdoorTemperatureText; set => SetProperty(ref _outdoorTemperatureText, value); }
    public DayAgeSelectionMode SelectionMode { get => _selectionMode; set => SetProperty(ref _selectionMode, value); }
    public string Summary { get => _summary; set => SetProperty(ref _summary, value); }
    public ObservableCollection<CurveTestResultRowViewModel> ResultRows { get; } = [];
}

public sealed record CurveTestResultRowViewModel(string Name, string Value);
public sealed record ResolvedValueItemRowViewModel(string BusinessName, string FieldName, string Value);

public sealed class ResolvedValueRowViewModel : ViewModelBase
{
    private readonly Action<bool, string> _saveAction;
    private bool _isVerified;
    private string _comment;

    public ResolvedValueRowViewModel(
        string key,
        string name,
        string value,
        IReadOnlyList<ResolvedValueItemRowViewModel> valueItems,
        string unit,
        string formula,
        string source,
        string functionName,
        string notes,
        bool isVerified,
        string comment,
        Action<bool, string> saveAction)
    {
        Key = key;
        Name = name;
        Value = value;
        ValueItems = new ObservableCollection<ResolvedValueItemRowViewModel>(valueItems);
        Unit = unit;
        Formula = formula;
        Source = source;
        FunctionName = functionName;
        Notes = notes;
        _isVerified = isVerified;
        _comment = comment;
        _saveAction = saveAction;
    }

    public string Key { get; }
    public string Name { get; }
    public string Value { get; }
    public string ScalarValueDisplay => HasValueItems ? string.Empty : Value;
    public ObservableCollection<ResolvedValueItemRowViewModel> ValueItems { get; }
    public bool HasValueItems => ValueItems.Count > 0;
    public bool HasScalarValue => !HasValueItems;
    public string Unit { get; }
    public string Formula { get; }
    public string Source { get; }
    public string FunctionName { get; }
    public string Notes { get; }

    public bool IsVerified
    {
        get => _isVerified;
        set
        {
            if (SetProperty(ref _isVerified, value))
            {
                _saveAction(_isVerified, _comment);
            }
        }
    }

    public string Comment
    {
        get => _comment;
        set
        {
            if (SetProperty(ref _comment, value))
            {
                _saveAction(_isVerified, _comment);
            }
        }
    }
}

public sealed record BusinessPropertyRowViewModel(string BusinessMeaning, string StructurePath, string DatabaseLocation, string Value);
public sealed record GasRuleRowViewModel(string GasType, string StartDayAge, string StopDayAge, string StartTime, string StopTime, string UpperLimitDeviation, string ExceedUpperLimitAirVolumeAdd, string LowerLimitDeviation, string UnderUpperLimitAirVolumeReduce, string NormallyOpen, string StructurePath, string DatabaseLocation);
public sealed record DayAgeVentilationRowViewModel(string DayAge, string TranVentMinValue, string TranVentMaxValue, string MaxValueLimit, string LongVentLevelLimit, string StructurePath, string DatabaseLocation);
public sealed record DayAgeRespiratoryRowViewModel(string DayAge, string OutdoorTemp, string TargetValue, string StructurePath, string DatabaseLocation);
public sealed record DayAgeTemperatureRowViewModel(string DayAge, string TargetTemperature, string ComfortTemperature, string LowAlarmTemperature, string UpperAlarmTemperature, string LongUpperAlarmTemperature, string StartHeatingTemperature, string StartLongWindTemperature, string StartRefrigerationTemperature, string StructurePath, string DatabaseLocation);
public sealed record DayAgeWeatherRowViewModel(string DayAge, string HumidityHeatCompCoefficient, string AirCoolingCompCoefficient, string CO2UpperLimit, string CO2LowerLimit, string NH3UpperLimit, string HeatStressIndex, string TargetHumidity, string StructurePath, string DatabaseLocation);
public sealed record DayAgeWeightRowViewModel(string DayAge, string Weight, string StructurePath, string DatabaseLocation);
public sealed record FixedFanRowViewModel(string Name, string TotalAirVolume, string OperatingMode, string StructurePath, string DatabaseLocation);
public sealed record VariableFanRowViewModel(string Name, string ModelName, string OpenFrequency, string StructurePath, string DatabaseLocation);
public sealed record FanSettingRowViewModel(string SlotName, string FanCode, string FanName, string AirVolume, string StructurePath, string DatabaseLocation);
