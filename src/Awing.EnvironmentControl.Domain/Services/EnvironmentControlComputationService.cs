using Awing.EnvironmentControl.Domain.Models;

namespace Awing.EnvironmentControl.Domain.Services;

public sealed class EnvironmentControlComputationService
{
    public EnvironmentControlComputationResult Compute(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlScenario scenario)
    {
        var dayAge = scenario.EffectiveDayAge(configuration);
        var currentQuantity = scenario.EffectiveCurrentQuantity(configuration);
        var ventilation = configuration.Ventilation;

        var activeTemperature = SelectByDayAge(ventilation.DayAgeTemperatureCurves, dayAge, item => item.DayAge);
        var activeWeather = SelectByDayAge(ventilation.DayAgeWeatherCurves, dayAge, item => item.DayAge);
        var activeVentilation = SelectByDayAge(ventilation.DayAgeVentilationCurves, dayAge, item => item.DayAge);
        var activeRespiratoryCurve = SelectByDayAge(ventilation.DayAgeRespiratoryCurves, dayAge, item => item.DayAge);
        var activeWeight = SelectByDayAge(ventilation.DayAgeWeightCurves, dayAge, item => item.DayAge);
        var activeRespiratoryPoint = SelectRespiratoryPoint(activeRespiratoryCurve, scenario.OutdoorTemperature);

        double? weight = activeWeight?.Weight;
        double? respiratoryTarget = activeRespiratoryPoint?.TargetValue;
        var rectification = ventilation.Rectification;

        double? totalLiveWeight = weight is null ? null : currentQuantity * weight.Value;
        double? resolvedMinVentilationBase = totalLiveWeight is null || respiratoryTarget is null
            ? null
            : currentQuantity * weight.GetValueOrDefault() * (respiratoryTarget.Value + rectification.MiniRespiratoryCapacityRect);

        double? resolvedComfortTemperature = activeTemperature?.ComfortTemperature + rectification.ComfortTemperatureRect;
        double? resolvedStartLongWindTemperature = activeTemperature?.StartLongWindTemperature + rectification.StartLongWindTempDeviationRect;
        int? resolvedTranVentMinValue = activeVentilation is null ? null : activeVentilation.TranVentMinValue + rectification.TranVentMinValueRect;
        int? resolvedTranVentMaxValue = activeVentilation is null ? null : activeVentilation.TranVentMaxValue + rectification.TranVentMaxValueRect;
        double? humidityDeviation = activeWeather is null || scenario.IndoorHumidity is null
            ? null
            : scenario.IndoorHumidity - activeWeather.TargetHumidity;
        double? temperatureToComfortDelta = resolvedComfortTemperature is null || scenario.IndoorAverageTemperature is null
            ? null
            : scenario.IndoorAverageTemperature - resolvedComfortTemperature;
        double? temperatureToLongitudinalDelta = resolvedStartLongWindTemperature is null || scenario.IndoorAverageTemperature is null
            ? null
            : scenario.IndoorAverageTemperature - resolvedStartLongWindTemperature;

        var shouldDehumidify = scenario.AllowDehumidification
            && ventilation.Dehumidification.EnabledStatus
            && humidityDeviation is not null
            && humidityDeviation.Value >= ventilation.Dehumidification.StartDisposeHumidityDeviation;

        var co2Exceeded = activeWeather is not null && scenario.CO2 is not null && scenario.CO2 > activeWeather.CO2UpperLimit;
        var nh3Exceeded = activeWeather is not null && scenario.NH3 is not null && scenario.NH3 > activeWeather.NH3UpperLimit;
        var longitudinalCandidate = resolvedStartLongWindTemperature is not null
            && scenario.AllowLongitudinalVentilation
            && scenario.IndoorAverageTemperature is not null
            && scenario.IndoorAverageTemperature >= resolvedStartLongWindTemperature;

        var profile = new ResolvedVentilationProfile
        {
            CurrentDayAge = dayAge,
            CurrentQuantity = currentQuantity,
            ActiveTemperatureCurve = activeTemperature,
            ActiveWeatherCurve = activeWeather,
            ActiveVentilationCurve = activeVentilation,
            ActiveRespiratoryCurve = activeRespiratoryCurve,
            ActiveWeightCurve = activeWeight,
            ResolvedComfortTemperature = resolvedComfortTemperature,
            ResolvedStartLongWindTemperature = resolvedStartLongWindTemperature,
            ResolvedTranVentMinValue = resolvedTranVentMinValue,
            ResolvedTranVentMaxValue = resolvedTranVentMaxValue,
            ResolvedMinVentilationBase = resolvedMinVentilationBase,
            ResolvedCO2UpperLimit = activeWeather?.CO2UpperLimit,
            ResolvedCO2LowerLimit = activeWeather?.CO2LowerLimit,
            ResolvedNH3UpperLimit = activeWeather?.NH3UpperLimit,
            ResolvedTargetHumidity = activeWeather?.TargetHumidity
        };

        return new EnvironmentControlComputationResult
        {
            Scenario = scenario,
            VentilationProfile = profile,
            Values =
            [
                CreateDescriptor("scenario.dayAge", "场景输入", "测试日龄", dayAge, "日", "Scenario.OverrideDayAge ?? Breeding.DayAge", "EnvironmentControlScenario + BreedingInformationConfig", nameof(Compute)),
                CreateDescriptor("scenario.currentQuantity", "场景输入", "测试存栏", currentQuantity, "只", "Scenario.OverrideCurrentQuantity ?? Breeding.CurrentQuantity", "EnvironmentControlScenario + BreedingInformationConfig", nameof(Compute)),
                CreateDescriptor("scenario.outdoorTemperature", "场景输入", "室外温度", scenario.OutdoorTemperature, "°C", "Scenario.OutdoorTemperature", "EnvironmentControlScenario", nameof(Compute)),
                CreateDescriptor("scenario.indoorAverageTemperature", "场景输入", "舍内平均温度", scenario.IndoorAverageTemperature, "°C", "Scenario.IndoorAverageTemperature", "EnvironmentControlScenario", nameof(Compute)),
                CreateDescriptor("scenario.indoorHumidity", "场景输入", "舍内湿度", scenario.IndoorHumidity, "%", "Scenario.IndoorHumidity", "EnvironmentControlScenario", nameof(Compute)),
                CreateDescriptor("scenario.co2", "场景输入", "CO2", scenario.CO2, "ppm", "Scenario.CO2", "EnvironmentControlScenario", nameof(Compute)),
                CreateDescriptor("scenario.nh3", "场景输入", "NH3", scenario.NH3, "ppm", "Scenario.NH3", "EnvironmentControlScenario", nameof(Compute)),
                CreateDescriptor("scenario.pressure", "场景输入", "静压/负压", scenario.Pressure, "Pa", "Scenario.Pressure", "EnvironmentControlScenario", nameof(Compute)),
                CreateDescriptor("scenario.daytime", "场景输入", "是否白天", scenario.IsDaytime, null, "Scenario.IsDaytime", "EnvironmentControlScenario", nameof(Compute)),
                CreateDescriptor("scenario.heating", "场景输入", "加热状态", scenario.HeatingActive, null, "Scenario.HeatingActive", "EnvironmentControlScenario", nameof(Compute)),

                CreateDescriptor("matched.temperatureCurve", "曲线命中", "命中温度曲线日龄", activeTemperature?.DayAge, "日", "Max(DayAgeTemperatureCurve.DayAge <= 当前日龄)", "DayAgeTemperatureCurve", nameof(SelectByDayAge)),
                CreateDescriptor("matched.weatherCurve", "曲线命中", "命中环境曲线日龄", activeWeather?.DayAge, "日", "Max(DayAgeWeatherCurve.DayAge <= 当前日龄)", "DayAgeWeatherCurve", nameof(SelectByDayAge)),
                CreateDescriptor("matched.ventilationCurve", "曲线命中", "命中通风曲线日龄", activeVentilation?.DayAge, "日", "Max(DayAgeVentilationCurve.DayAge <= 当前日龄)", "DayAgeVentilationCurve", nameof(SelectByDayAge)),
                CreateDescriptor("matched.respiratoryCurve", "曲线命中", "命中呼吸量曲线日龄", activeRespiratoryCurve?.DayAge, "日", "Max(DayAgeRespiratoryCapacityCurve.DayAge <= 当前日龄)", "DayAgeRespiratoryCapacityCurve", nameof(SelectByDayAge)),
                CreateDescriptor("matched.weightCurve", "曲线命中", "命中体重曲线日龄", activeWeight?.DayAge, "日", "Max(DayAgeWeightCurve.DayAge <= 当前日龄)", "DayAgeWeightCurve", nameof(SelectByDayAge)),
                CreateDescriptor("matched.respiratoryPoint", "曲线命中", "命中呼吸量温度点", activeRespiratoryPoint?.OutdoorTemp, "°C", "Max(List.OutdoorTemp <= 室外温度)", "DayAgeRespiratoryCapacityCurve.List", nameof(SelectRespiratoryPoint)),

                CreateDescriptor("intermediate.weight", "中间变量", "命中单只体重", weight, "kg", "ActiveWeightCurve.Weight", "DayAgeWeightCurve", nameof(Compute)),
                CreateDescriptor("intermediate.totalLiveWeight", "中间变量", "总活体重量", totalLiveWeight, "kg", "CurrentQuantity * Weight", "Scenario + DayAgeWeightCurve", nameof(Compute)),
                CreateDescriptor("intermediate.respiratoryTarget", "中间变量", "命中呼吸量目标", respiratoryTarget, "m3/h/kg", "ActiveRespiratoryPoint.TargetValue", "DayAgeRespiratoryCapacityCurve.List", nameof(Compute)),
                CreateDescriptor("intermediate.humidityDeviation", "中间变量", "湿度偏差", humidityDeviation, "%", "IndoorHumidity - TargetHumidity", "Scenario + DayAgeWeatherCurve", nameof(Compute)),
                CreateDescriptor("intermediate.temperatureToComfortDelta", "中间变量", "距舒适温度偏差", temperatureToComfortDelta, "°C", "IndoorAverageTemperature - ResolvedComfortTemperature", "Scenario + DayAgeTemperatureCurve + VentilationQuantityRectification", nameof(Compute)),
                CreateDescriptor("intermediate.temperatureToLongitudinalDelta", "中间变量", "距纵向启动温差", temperatureToLongitudinalDelta, "°C", "IndoorAverageTemperature - ResolvedStartLongWindTemperature", "Scenario + DayAgeTemperatureCurve + VentilationQuantityRectification", nameof(Compute)),
                CreateDescriptor("intermediate.resolvedMinVentilationBase", "中间变量", "解析后最小通风基础值", resolvedMinVentilationBase, "m3/h", "CurrentQuantity * Weight * (RespiratoryTarget + MiniRespiratoryCapacityRect)", "Scenario + DayAgeWeightCurve + DayAgeRespiratoryCapacityCurve + VentilationQuantityRectification", nameof(Compute)),

                CreateDescriptor("resolved.comfortTemperature", "解析结果", "修正后舒适温度", resolvedComfortTemperature, "°C", "ComfortTemperature + ComfortTemperatureRect", "DayAgeTemperatureCurve + VentilationQuantityRectification", nameof(Compute)),
                CreateDescriptor("resolved.startLongWindTemperature", "解析结果", "修正后纵向启动温度", resolvedStartLongWindTemperature, "°C", "StartLongWindTemperature + StartLongWindTempDeviationRect", "DayAgeTemperatureCurve + VentilationQuantityRectification", nameof(Compute)),
                CreateDescriptor("resolved.tranVentMinValue", "解析结果", "修正后过渡最小风量", resolvedTranVentMinValue, "m3/h", "TranVentMinValue + TranVentMinValueRect", "DayAgeVentilationCurve + VentilationQuantityRectification", nameof(Compute)),
                CreateDescriptor("resolved.tranVentMaxValue", "解析结果", "修正后过渡最大风量", resolvedTranVentMaxValue, "m3/h", "TranVentMaxValue + TranVentMaxValueRect", "DayAgeVentilationCurve + VentilationQuantityRectification", nameof(Compute)),
                CreateDescriptor("resolved.co2UpperLimit", "解析结果", "解析后 CO2 上限", activeWeather?.CO2UpperLimit, "ppm", "ActiveWeatherCurve.CO2UpperLimit", "DayAgeWeatherCurve", nameof(Compute)),
                CreateDescriptor("resolved.co2LowerLimit", "解析结果", "解析后 CO2 下限", activeWeather?.CO2LowerLimit, "ppm", "ActiveWeatherCurve.CO2LowerLimit", "DayAgeWeatherCurve", nameof(Compute)),
                CreateDescriptor("resolved.nh3UpperLimit", "解析结果", "解析后 NH3 上限", activeWeather?.NH3UpperLimit, "ppm", "ActiveWeatherCurve.NH3UpperLimit", "DayAgeWeatherCurve", nameof(Compute)),
                CreateDescriptor("resolved.targetHumidity", "解析结果", "解析后目标湿度", activeWeather?.TargetHumidity, "%", "ActiveWeatherCurve.TargetHumidity", "DayAgeWeatherCurve", nameof(Compute)),

                CreateDescriptor("decision.co2Exceeded", "决策判断", "是否触发 CO2 超限", co2Exceeded, null, "Scenario.CO2 > ActiveWeatherCurve.CO2UpperLimit", "Scenario + DayAgeWeatherCurve", nameof(Compute)),
                CreateDescriptor("decision.nh3Exceeded", "决策判断", "是否触发 NH3 超限", nh3Exceeded, null, "Scenario.NH3 > ActiveWeatherCurve.NH3UpperLimit", "Scenario + DayAgeWeatherCurve", nameof(Compute)),
                CreateDescriptor("decision.shouldDehumidify", "决策判断", "是否满足除湿条件", shouldDehumidify, null, "AllowDehumidification && EnabledStatus && HumidityDeviation >= StartDisposeHumidityDeviation", "Scenario + DehumidificationConfig + DayAgeWeatherCurve", nameof(Compute)),
                CreateDescriptor("decision.longitudinalCandidate", "决策判断", "是否满足纵向通风候选", longitudinalCandidate, null, "AllowLongitudinalVentilation && IndoorAverageTemperature >= ResolvedStartLongWindTemperature", "Scenario + DayAgeTemperatureCurve + VentilationQuantityRectification", nameof(Compute)),
                CreateDescriptor("decision.wetCurtainActive", "决策判断", "湿帘当前状态", scenario.WetCurtainActive, null, "Scenario.WetCurtainActive", "EnvironmentControlScenario", nameof(Compute))
            ]
        };
    }

    private static ResolvedValueDescriptor CreateDescriptor(
        string key,
        string category,
        string name,
        object? value,
        string? unit,
        string formula,
        string source,
        string functionName,
        string? notes = null) =>
        new()
        {
            Key = key,
            Category = category,
            Name = name,
            Value = FormatValue(value),
            Unit = unit,
            Formula = formula,
            Source = source,
            FunctionName = functionName,
            Notes = notes
        };

    private static OutdoorRespiratoryPoint? SelectRespiratoryPoint(DayAgeRespiratoryCurveEntry? curve, double? outdoorTemperature)
    {
        if (curve is null || curve.Points.Count == 0)
        {
            return null;
        }

        if (outdoorTemperature is null)
        {
            return curve.Points.First();
        }

        return curve.Points
            .Where(item => item.OutdoorTemp <= outdoorTemperature)
            .OrderByDescending(item => item.OutdoorTemp)
            .FirstOrDefault()
            ?? curve.Points.OrderBy(item => item.OutdoorTemp).First();
    }

    private static string FormatValue(object? value) =>
        value switch
        {
            null => "null",
            bool flag => flag ? "true" : "false",
            double number => number.ToString("0.###"),
            float number => number.ToString("0.###"),
            decimal number => number.ToString("0.###"),
            DateTimeOffset dto => dto.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss"),
            _ => value.ToString() ?? string.Empty
        };

    private static T? SelectByDayAge<T>(IReadOnlyList<T> items, int dayAge, Func<T, int> dayAgeSelector)
        where T : class =>
        items.Where(item => dayAgeSelector(item) <= dayAge).OrderByDescending(dayAgeSelector).FirstOrDefault()
        ?? items.OrderBy(dayAgeSelector).FirstOrDefault();
}
