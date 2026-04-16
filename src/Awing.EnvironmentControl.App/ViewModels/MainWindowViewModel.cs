using System.Collections;
using System.Collections.ObjectModel;
using System.Reflection;
using Awing.EnvironmentControl.Domain.Models;
using Awing.EnvironmentControl.Domain.Services;
using Awing.EnvironmentControl.Infrastructure;

namespace Awing.EnvironmentControl.App.ViewModels;

public sealed class MainWindowViewModel : ViewModelBase
{
    private readonly EnvironmentControlConfiguration _configuration;
    private readonly EnvironmentControlComputationService _computationService;

    private string _summary = string.Empty;
    private string _status = string.Empty;

    public MainWindowViewModel(EnvironmentControlConfiguration configuration, string databasePath)
    {
        _configuration = configuration;
        _computationService = new EnvironmentControlComputationService();

        Status = $"数据源: {databasePath}";
        EnvironmentInput = ScenarioInputViewModel.FromScenario(EnvironmentControlScenarioFactory.CreateDefault(configuration));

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

    public ScenarioInputViewModel EnvironmentInput { get; }

    public ObservableCollection<BusinessGroupViewModel> ParameterGroups { get; } = [];
    public ObservableCollection<GasRuleRowViewModel> GasRuleRows { get; } = [];
    public ObservableCollection<DayAgeVentilationRowViewModel> DayAgeVentilationRows { get; } = [];
    public ObservableCollection<DayAgeRespiratoryRowViewModel> DayAgeRespiratoryRows { get; } = [];
    public ObservableCollection<DayAgeTemperatureRowViewModel> DayAgeTemperatureRows { get; } = [];
    public ObservableCollection<DayAgeWeatherRowViewModel> DayAgeWeatherRows { get; } = [];
    public ObservableCollection<DayAgeWeightRowViewModel> DayAgeWeightRows { get; } = [];
    public ObservableCollection<VentilationLevelCardViewModel> TransitionalLevelCards { get; } = [];
    public ObservableCollection<VentilationLevelCardViewModel> LongitudinalLevelCards { get; } = [];
    public ObservableCollection<FanUnitGroupCardViewModel> FanUnitGroupCards { get; } = [];
    public ObservableCollection<BusinessPropertyRowViewModel> StirringFanOverviewRows { get; } = [];
    public ObservableCollection<StructuredCardViewModel> StirringFanCards { get; } = [];
    public ObservableCollection<ResolvedGroupViewModel> ResolvedGroups { get; } = [];

    public static MainWindowViewModel CreateDefault()
    {
        var root = ResolveWorkspaceRoot(AppContext.BaseDirectory);
        var databasePath = Path.Combine(root, "AwingIoT.db");

        var repository = new EnvironmentControlConfigurationRepository();
        var configuration = repository.Load(databasePath);

        return new MainWindowViewModel(configuration, databasePath);
    }

    public void ResetScenario()
    {
        EnvironmentInput.Load(EnvironmentControlScenarioFactory.CreateDefault(_configuration));
        RefreshComputation();
    }

    public void RefreshComputation()
    {
        var scenario = EnvironmentInput.ToScenario();
        var result = _computationService.Compute(_configuration, scenario);

        Summary =
            $"数据库日龄 {_configuration.Breeding.DayAge}，测试日龄 {scenario.EffectiveDayAge(_configuration)}，" +
            $"数据库存栏 {_configuration.Breeding.CurrentQuantity}，测试存栏 {scenario.EffectiveCurrentQuantity(_configuration)}";

        Replace(ResolvedGroups, BuildResolvedGroups(result));
    }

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
                FormatNullableScalar(item.ComfortTemperature),
                FormatNullableScalar(item.LowAlarmTemperature),
                FormatNullableScalar(item.UpperAlarmTemperature),
                FormatNullableScalar(item.LongUpperAlarmTemperature),
                FormatNullableScalar(item.StartHeatingTemperature),
                FormatNullableScalar(item.StartLongWindTemperature),
                FormatNullableScalar(item.StartRefrigerationTemperature),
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

    private static IReadOnlyList<ResolvedGroupViewModel> BuildResolvedGroups(EnvironmentControlComputationResult computation) =>
        computation.Values
            .GroupBy(item => item.Category)
            .Select(group => new ResolvedGroupViewModel(
                group.Key,
                group.Select(item => new ResolvedValueRowViewModel(
                    item.Name,
                    item.Value,
                    item.Unit ?? string.Empty,
                    item.Formula,
                    item.Source,
                    item.FunctionName,
                    item.Notes ?? string.Empty)).ToList()))
            .ToList();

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

    private static string ResolveWorkspaceRoot(string current)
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

        throw new DirectoryNotFoundException("Unable to locate LiteDB database from current directory.");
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
    private double? _pressure;
    private bool _isDaytime;
    private bool _heatingActive;
    private bool _allowDehumidification;
    private bool _allowLongitudinalVentilation;
    private bool _wetCurtainActive;

    public int? DayAge { get => _dayAge; set => SetProperty(ref _dayAge, value); }
    public int? CurrentQuantity { get => _currentQuantity; set => SetProperty(ref _currentQuantity, value); }
    public double? OutdoorTemperature { get => _outdoorTemperature; set => SetProperty(ref _outdoorTemperature, value); }
    public double? IndoorAverageTemperature { get => _indoorAverageTemperature; set => SetProperty(ref _indoorAverageTemperature, value); }
    public double? IndoorHumidity { get => _indoorHumidity; set => SetProperty(ref _indoorHumidity, value); }
    public int? CO2 { get => _co2; set => SetProperty(ref _co2, value); }
    public int? NH3 { get => _nh3; set => SetProperty(ref _nh3, value); }
    public double? Pressure { get => _pressure; set => SetProperty(ref _pressure, value); }
    public bool IsDaytime { get => _isDaytime; set => SetProperty(ref _isDaytime, value); }
    public bool HeatingActive { get => _heatingActive; set => SetProperty(ref _heatingActive, value); }
    public bool AllowDehumidification { get => _allowDehumidification; set => SetProperty(ref _allowDehumidification, value); }
    public bool AllowLongitudinalVentilation { get => _allowLongitudinalVentilation; set => SetProperty(ref _allowLongitudinalVentilation, value); }
    public bool WetCurtainActive { get => _wetCurtainActive; set => SetProperty(ref _wetCurtainActive, value); }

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
public sealed record ResolvedValueRowViewModel(string Name, string Value, string Unit, string Formula, string Source, string FunctionName, string Notes);
