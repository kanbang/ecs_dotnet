using System.Collections;
using System.Globalization;
using Awing.EnvironmentControl.Domain.Models;

namespace Awing.EnvironmentControl.Domain.Services;

public sealed class EnvironmentControlComputationService
{
    public DayAgeTemperatureCurveEntry? ResolveTemperatureCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        SelectByDayAge(
            configuration.Ventilation.DayAgeTemperatureCurves,
            dayAge,
            item => item.DayAge,
            mode,
            InterpolateTemperatureCurve);

    public DayAgeWeatherCurveEntry? ResolveWeatherCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        SelectByDayAge(
            configuration.Ventilation.DayAgeWeatherCurves,
            dayAge,
            item => item.DayAge,
            mode,
            InterpolateWeatherCurve);

    public DayAgeVentilationCurveEntry? ResolveVentilationCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        SelectByDayAge(
            configuration.Ventilation.DayAgeVentilationCurves,
            dayAge,
            item => item.DayAge,
            mode,
            InterpolateVentilationCurve);

    public DayAgeWeightCurveEntry? ResolveWeightCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        SelectByDayAge(
            configuration.Ventilation.DayAgeWeightCurves,
            dayAge,
            item => item.DayAge,
            mode,
            InterpolateWeightCurve);

    public DayAgeRespiratoryCurveEntry? ResolveRespiratoryCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        SelectByDayAge(
            configuration.Ventilation.DayAgeRespiratoryCurves,
            dayAge,
            item => item.DayAge,
            mode,
            InterpolateRespiratoryCurve);

    public OutdoorRespiratoryPoint? ResolveRespiratoryPointByCurve(
        DayAgeRespiratoryCurveEntry? curve,
        double? outdoorTemperature,
        DayAgeSelectionMode mode)
    {
        if (curve is null || curve.Points.Count == 0 || outdoorTemperature is null)
        {
            return curve?.Points.FirstOrDefault();
        }

        return SelectByNumeric(
            curve.Points,
            outdoorTemperature.Value,
            item => item.OutdoorTemp,
            mode,
            (lower, upper, ratio) => new OutdoorRespiratoryPoint
            {
                OutdoorTemp = InterpolateInt(lower.OutdoorTemp, upper.OutdoorTemp, ratio),
                TargetValue = InterpolateDouble(lower.TargetValue, upper.TargetValue, ratio)
            });
    }

    public OutdoorRespiratoryPoint? ResolveRespiratoryPoint(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        double outdoorTemperature,
        DayAgeSelectionMode mode)
    {
        var curve = ResolveRespiratoryCurve(configuration, dayAge, mode);
        if (curve is null || curve.Points.Count == 0)
        {
            return null;
        }

        return ResolveRespiratoryPointByCurve(curve, outdoorTemperature, mode);
    }

    public EnvironmentControlComputationResult Compute(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlScenario scenario)
    {
        var dayAge = scenario.EffectiveDayAge(configuration);
        var currentQuantity = scenario.EffectiveCurrentQuantity(configuration);
        var ventilation = configuration.Ventilation;

        var activeTemperature = SelectByDayAge(
            ventilation.DayAgeTemperatureCurves,
            dayAge,
            item => item.DayAge,
            DayAgeSelectionMode.LinearInterpolation,
            InterpolateTemperatureCurve);
        var activeWeather = SelectByDayAge(
            ventilation.DayAgeWeatherCurves,
            dayAge,
            item => item.DayAge,
            DayAgeSelectionMode.LinearInterpolation,
            InterpolateWeatherCurve);
        var activeVentilation = SelectByDayAge(
            ventilation.DayAgeVentilationCurves,
            dayAge,
            item => item.DayAge,
            DayAgeSelectionMode.LinearInterpolation,
            InterpolateVentilationCurve);
        var activeRespiratoryCurve = ResolveRespiratoryCurve(
            configuration,
            dayAge,
            DayAgeSelectionMode.LinearInterpolation);
        var activeWeight = SelectByDayAge(
            ventilation.DayAgeWeightCurves,
            dayAge,
            item => item.DayAge,
            DayAgeSelectionMode.LinearInterpolation,
            InterpolateWeightCurve);
        var activeRespiratoryPoint = scenario.OutdoorTemperature is null
            ? null
            : ResolveRespiratoryPoint(
                configuration,
                dayAge,
                scenario.OutdoorTemperature.Value,
                DayAgeSelectionMode.LinearInterpolation);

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
        int? resolvedMaxValueLimit = activeVentilation?.MaxValueLimit;
        int? resolvedLongVentLevelLimit = activeVentilation?.LongVentLevelLimit;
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
        double? minVentBaseRaw = weight is null || respiratoryTarget is null
            ? null
            : currentQuantity * weight.Value * respiratoryTarget.Value;
        var minVentBaseAfterRespiratoryRect = resolvedMinVentilationBase;
        double? minVentBaseAfterQuantityRect = minVentBaseAfterRespiratoryRect is null
            ? null
            : minVentBaseAfterRespiratoryRect.Value + rectification.MiniVentilationQuantityRect;

        var longitudinalWindSpeedCheck = scenario.AllowLongitudinalVentilation;
        var longitudinalOutdoorTempThreshold = resolvedLongVentLevelLimit is null
            ? null
            : resolvedLongVentLevelLimit + ventilation.Strategy.LongitudinalVentilation.OutLowTempLimitDeviation;
        var longitudinalOutdoorTempCheck = longitudinalOutdoorTempThreshold is not null
            && scenario.OutdoorTemperature is not null
            && scenario.OutdoorTemperature > longitudinalOutdoorTempThreshold;
        var longitudinalIndoorTempThreshold = resolvedStartLongWindTemperature;
        var longitudinalIndoorTempCheck = longitudinalIndoorTempThreshold is not null
            && scenario.IndoorAverageTemperature is not null
            && scenario.IndoorAverageTemperature >= longitudinalIndoorTempThreshold;
        var longitudinalCandidate = longitudinalWindSpeedCheck
            && longitudinalOutdoorTempCheck
            && longitudinalIndoorTempCheck;

        var ventilationMode = ResolveVentilationMode(
            longitudinalCandidate,
            scenario.IndoorAverageTemperature,
            resolvedComfortTemperature);
        var ventilationModeReason = ResolveVentilationModeReason(
            ventilationMode,
            longitudinalWindSpeedCheck,
            longitudinalOutdoorTempCheck,
            longitudinalIndoorTempCheck,
            scenario.IndoorAverageTemperature,
            resolvedComfortTemperature);

        var miniVentVariationRatio = ResolveMiniVentVariationRatio(
            temperatureToComfortDelta,
            ventilation.Strategy.MiniVentilation.MinTempChange,
            ventilation.Strategy.MiniVentilation.MinVariation,
            ventilation.Strategy.MiniVentilation.MaxVariation,
            resolvedLongVentLevelLimit,
            resolvedComfortTemperature);
        var miniVentHasPreviousFinalDemand = false;

        var transitionalBaseAirVolumeRaw = ResolveTransitionalBaseAirVolume(
            resolvedTranVentMinValue,
            resolvedTranVentMaxValue,
            scenario.IndoorAverageTemperature,
            resolvedComfortTemperature,
            resolvedLongVentLevelLimit);
        var transitionalBaseAirVolumeCapped = CapAirVolume(transitionalBaseAirVolumeRaw, resolvedMaxValueLimit);
        var transitionalHasPreviousFinalDemand = false;
        double? transitionalPreviousFinalDemand = null;
        double? transitionalRequestedVariationRatio = transitionalHasPreviousFinalDemand
            ? ResolveRequestedVariationRatio(transitionalBaseAirVolumeCapped, transitionalPreviousFinalDemand)
            : null;
        double? transitionalClampedVariationRatio = transitionalRequestedVariationRatio is null
            ? null
            : Clamp(
                transitionalRequestedVariationRatio.Value,
                ventilation.Strategy.TransitionalVentilation.MinVariation / 100.0,
                ventilation.Strategy.TransitionalVentilation.MaxVariation / 100.0);
        var transitionalSmoothedAirVolume = ResolveSmoothedAirVolume(
            transitionalBaseAirVolumeCapped,
            transitionalPreviousFinalDemand,
            ventilation.Strategy.TransitionalVentilation.MinVariation,
            ventilation.Strategy.TransitionalVentilation.MaxVariation);

        var selectedLongitudinalLevel = ResolveLongitudinalLevel(
            ventilation.LongitudinalLevels,
            scenario.IndoorAverageTemperature,
            resolvedLongVentLevelLimit);
        var longitudinalBaseAirVolumeRaw = selectedLongitudinalLevel?.LevelAirVolume;
        var longitudinalBaseAirVolumeCapped = CapAirVolume(longitudinalBaseAirVolumeRaw, resolvedMaxValueLimit);

        double? baseAirVolumeRaw = ventilationMode switch
        {
            "LongitudinalVentilation" => longitudinalBaseAirVolumeRaw,
            "TransitionalVentilation" => transitionalSmoothedAirVolume,
            _ => minVentBaseAfterQuantityRect
        };
        double? baseAirVolumeFinal = ventilationMode switch
        {
            "LongitudinalVentilation" => longitudinalBaseAirVolumeCapped,
            "TransitionalVentilation" => transitionalSmoothedAirVolume,
            _ => minVentBaseAfterQuantityRect is null || minVentBaseAfterRespiratoryRect is null
                ? minVentBaseAfterQuantityRect
                : Math.Max(minVentBaseAfterQuantityRect.Value, minVentBaseAfterRespiratoryRect.Value)
        };

        var selectedTransitionalLevel = ResolveTransitionalLevel(ventilation.TransitionalLevels, baseAirVolumeFinal);
        int? selectedTransitionalLevelMinAirVolume = selectedTransitionalLevel is null ? null : selectedTransitionalLevel.AirVolume.DefaultIfEmpty().Min();
        int? selectedTransitionalLevelMaxAirVolume = selectedTransitionalLevel is null ? null : selectedTransitionalLevel.AirVolume.DefaultIfEmpty().Max();
        double? selectedTransitionalLevelMidAirVolume = selectedTransitionalLevel is null
            ? null
            : CalculateTransitionalLevelMidpoint(selectedTransitionalLevel);
        var airVolumeControlPriority = "VariableFan -> OpenDuration -> AlternateRunNum";
        var upgradeDelaySeconds = ventilation.Strategy.AirVolumeChangeLimit.UpgradeDelayTime;
        var downgradeDelaySeconds = ventilation.Strategy.AirVolumeChangeLimit.DownGradeDelayTime;
        var currentClockTime = DateTimeOffset.Now.TimeOfDay;

        var co2GasRule = FindGasRule(ventilation.GasRules, "CO2");
        var nh3GasRule = FindGasRule(ventilation.GasRules, "NH3");

        var co2RuleDayAgeActive = IsDayAgeInRange(dayAge, co2GasRule?.StartDayAge, co2GasRule?.StopDayAge);
        var co2RuleTimeActive = IsTimeWindowActive(co2GasRule?.StartTime, co2GasRule?.StopTime, currentClockTime);
        var co2RuleActive = co2GasRule is not null && co2RuleDayAgeActive && co2RuleTimeActive;
        double? co2UpperLimit = activeWeather is null || co2GasRule is null
            ? null
            : activeWeather.CO2UpperLimit + co2GasRule.UpperLimitDeviation;
        double? co2LowerLimit = activeWeather is null || co2GasRule?.LowerLimitDeviation is null
            ? null
            : activeWeather.CO2LowerLimit + co2GasRule.LowerLimitDeviation.Value;
        var co2HighTriggered = co2RuleActive
            && scenario.CO2 is not null
            && co2UpperLimit is not null
            && scenario.CO2 > co2UpperLimit;
        var co2LowTriggered = co2RuleActive
            && ventilationMode != "LongitudinalVentilation"
            && scenario.CO2 is not null
            && co2LowerLimit is not null
            && scenario.CO2 < co2LowerLimit;
        var co2AdjustedAirVolume = ResolveGasAdjustedAirVolume(
            baseAirVolumeFinal,
            co2HighTriggered,
            co2GasRule?.ExceedUpperLimitAirVolumeAdd,
            co2LowTriggered,
            co2GasRule?.UnderUpperLimitAirVolumeReduce);

        var nh3RuleDayAgeActive = IsDayAgeInRange(dayAge, nh3GasRule?.StartDayAge, nh3GasRule?.StopDayAge);
        var nh3RuleTimeActive = IsTimeWindowActive(nh3GasRule?.StartTime, nh3GasRule?.StopTime, currentClockTime);
        var nh3RuleActive = nh3GasRule is not null && nh3RuleDayAgeActive && nh3RuleTimeActive;
        double? nh3UpperLimit = activeWeather is null || nh3GasRule is null
            ? null
            : activeWeather.NH3UpperLimit + nh3GasRule.UpperLimitDeviation;
        var nh3HighTriggered = nh3RuleActive
            && scenario.NH3 is not null
            && nh3UpperLimit is not null
            && scenario.NH3 > nh3UpperLimit;
        var nh3AdjustedAirVolume = ResolveGasAdjustedAirVolume(
            baseAirVolumeFinal,
            nh3HighTriggered,
            nh3GasRule?.ExceedUpperLimitAirVolumeAdd,
            reductionTriggered: false,
            reductionPercent: null);

        var gasCorrectionTriggered = co2HighTriggered || co2LowTriggered || nh3HighTriggered;
        double? gasCorrectedAirVolume = co2HighTriggered || co2LowTriggered
            ? co2AdjustedAirVolume
            : nh3HighTriggered
                ? nh3AdjustedAirVolume
                : null;
        var gasCorrectionReason = co2HighTriggered
            ? "CO2High"
            : co2LowTriggered
                ? "CO2Low"
                : nh3HighTriggered
                    ? "NH3High"
                    : "None";

        var dehumidificationDayAgeActive = IsDayAgeInRange(
            dayAge,
            ventilation.Dehumidification.StartDayAge,
            ventilation.Dehumidification.StopDayAge);
        var dehumidificationTimeActive = IsTimeWindowActive(
            ventilation.Dehumidification.StartTime,
            ventilation.Dehumidification.StopTime,
            currentClockTime);
        var dehumidificationHumidityTriggered = humidityDeviation is not null
            && humidityDeviation >= ventilation.Dehumidification.StartDisposeHumidityDeviation;
        var dehumidificationBlockedByWetCurtain = ventilation.Dehumidification.WHStopDisposeHumidity && scenario.WetCurtainActive;
        var dehumidificationBlockedByHeating = ventilation.Dehumidification.UnderHeatStopDisposeHumidity && scenario.HeatingActive;
        var dehumidificationTriggered =
            scenario.AllowDehumidification
            && ventilation.Dehumidification.EnabledStatus
            && dehumidificationDayAgeActive
            && dehumidificationTimeActive
            && dehumidificationHumidityTriggered
            && !dehumidificationBlockedByWetCurtain
            && !dehumidificationBlockedByHeating
            && !gasCorrectionTriggered;
        var dehumidifiedAirVolume = ResolveDehumidifiedAirVolume(
            baseAirVolumeFinal,
            dehumidificationTriggered,
            ventilation.Dehumidification.DisposeHumidityAirVolumeAdd);

        var finalDemandAirVolume = ResolveFinalDemandAirVolume(
            baseAirVolumeFinal,
            gasCorrectedAirVolume,
            gasCorrectionTriggered,
            dehumidifiedAirVolume,
            dehumidificationTriggered);

        double? lowestLongitudinalStartTempDeviation = ventilation.LongitudinalLevels.Count == 0
            ? null
            : ventilation.LongitudinalLevels.Min(item => item.StartTempDeviation);
        double? longitudinalExitIndoorTempThreshold = resolvedLongVentLevelLimit is null || lowestLongitudinalStartTempDeviation is null
            ? null
            : resolvedLongVentLevelLimit.Value + lowestLongitudinalStartTempDeviation.Value + ventilation.Strategy.LongitudinalVentilation.ExitTempDeviation;
        var longitudinalExitIndoorTempCheck = scenario.IndoorAverageTemperature is not null
            && longitudinalExitIndoorTempThreshold is not null
            && scenario.IndoorAverageTemperature < longitudinalExitIndoorTempThreshold;

        var transitionalTargetPressure = ResolveTransitionalTargetPressure(
            ventilation.NegativePressure.Transitional,
            scenario.OutdoorTemperature,
            scenario.IndoorAverageTemperature);
        double? longitudinalTargetPressure = ventilation.NegativePressure.Longitudinal.IsActive
            ? ventilation.NegativePressure.Longitudinal.TargetPressure
            : null;
        double? currentTargetPressure = ResolveCurrentTargetPressure(
            ventilationMode,
            ventilation.NegativePressure.Transitional.IsActive,
            transitionalTargetPressure,
            longitudinalTargetPressure);
        var currentPressureHysteresis = ventilationMode == "LongitudinalVentilation"
            ? ventilation.NegativePressure.Longitudinal.PressureHysteresis
            : ventilation.NegativePressure.Transitional.PressureHysteresis;
        double? pressureUpperBound = currentTargetPressure is null ? null : currentTargetPressure + currentPressureHysteresis;
        double? pressureLowerBound = currentTargetPressure is null ? null : currentTargetPressure - currentPressureHysteresis;
        var pressureDeviation = scenario.Pressure is null || currentTargetPressure is null
            ? null
            : scenario.Pressure - currentTargetPressure;
        var pressureNeedsOpenInlet = scenario.Pressure is not null && pressureLowerBound is not null && scenario.Pressure < pressureLowerBound;
        var pressureNeedsCloseInlet = scenario.Pressure is not null && pressureUpperBound is not null && scenario.Pressure > pressureUpperBound;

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

                CreateDescriptor("matched.temperatureCurve", "曲线命中", "温度曲线解析结构", activeTemperature, null, "默认按日龄线性插值；若无法插值则按最近日龄兜底", "DayAgeTemperatureCurve", nameof(SelectByDayAge)),
                CreateDescriptor("matched.weatherCurve", "曲线命中", "环境曲线解析结构", activeWeather, null, "默认按日龄线性插值；若无法插值则按最近日龄兜底", "DayAgeWeatherCurve", nameof(SelectByDayAge)),
                CreateDescriptor("matched.ventilationCurve", "曲线命中", "通风曲线解析结构", activeVentilation, null, "默认按日龄线性插值；若无法插值则按最近日龄兜底", "DayAgeVentilationCurve", nameof(SelectByDayAge)),
                CreateDescriptor("matched.respiratoryCurve", "曲线命中", "呼吸量日龄曲线解析结果", new
                {
                    DayAge = activeRespiratoryCurve?.DayAge,
                    OutdoorTemp = scenario.OutdoorTemperature,
                    TargetValue = activeRespiratoryPoint?.TargetValue
                }, null, "呼吸量解析依赖日龄与室外温度；当前展示本次计算真正使用的日龄、室外温度与目标呼吸量", "DayAgeRespiratoryCapacityCurve + Scenario.OutdoorTemperature", nameof(ResolveRespiratoryPoint)),
                CreateDescriptor("matched.weightCurve", "曲线命中", "体重曲线解析结构", activeWeight, null, "默认按日龄线性插值；若无法插值则按最近日龄兜底", "DayAgeWeightCurve", nameof(SelectByDayAge)),
                CreateDescriptor("intermediate.weight", "中间变量", "命中单只体重", weight, "kg", "ActiveWeightCurve.Weight", "DayAgeWeightCurve", nameof(Compute)),
                CreateDescriptor("intermediate.totalLiveWeight", "中间变量", "总活体重量", totalLiveWeight, "kg", "CurrentQuantity * Weight", "Scenario + DayAgeWeightCurve", nameof(Compute)),
                CreateDescriptor("intermediate.respiratoryTarget", "中间变量", "呼吸量目标值", respiratoryTarget, "m3/h/kg", "使用 dayAge + outdoorTemperature 共同解析，取 ActiveRespiratoryPoint.TargetValue", "DayAgeRespiratoryCapacityCurve + List + Scenario.OutdoorTemperature", nameof(ResolveRespiratoryPoint)),
                CreateDescriptor("intermediate.humidityDeviation", "中间变量", "湿度偏差", humidityDeviation, "%", "IndoorHumidity - TargetHumidity", "Scenario + DayAgeWeatherCurve", nameof(Compute)),
                CreateDescriptor("intermediate.temperatureToComfortDelta", "中间变量", "距舒适温度偏差", temperatureToComfortDelta, "°C", "IndoorAverageTemperature - ResolvedComfortTemperature", "Scenario + DayAgeTemperatureCurve + VentilationQuantityRectification", nameof(Compute)),
                CreateDescriptor("intermediate.temperatureToLongitudinalDelta", "中间变量", "距纵向启动温差", temperatureToLongitudinalDelta, "°C", "IndoorAverageTemperature - ResolvedStartLongWindTemperature", "Scenario + DayAgeTemperatureCurve + VentilationQuantityRectification", nameof(Compute)),
                CreateDescriptor("intermediate.resolvedMinVentilationBase", "中间变量", "解析后最小通风基础值", resolvedMinVentilationBase, "m3/h", "CurrentQuantity * Weight * (RespiratoryTarget + MiniRespiratoryCapacityRect)", "Scenario + DayAgeWeightCurve + DayAgeRespiratoryCapacityCurve + VentilationQuantityRectification", nameof(Compute)),
                CreateDescriptor("intermediate.resolvedMaxValueLimit", "中间变量", "当前日龄最大风量限制", resolvedMaxValueLimit, "m3/h", "ActiveVentilationCurve.MaxValueLimit", "DayAgeVentilationCurve", nameof(Compute)),
                CreateDescriptor("intermediate.resolvedLongVentLevelLimit", "中间变量", "当前日龄纵向启用温度", resolvedLongVentLevelLimit, "°C", "ActiveVentilationCurve.LongVentLevelLimit", "DayAgeVentilationCurve", nameof(Compute)),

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
                CreateDescriptor("decision.wetCurtainActive", "决策判断", "湿帘当前状态", scenario.WetCurtainActive, null, "Scenario.WetCurtainActive", "EnvironmentControlScenario", nameof(Compute)),

                CreateDescriptor("mode.longitudinal.windSpeedCheck", "模式选择", "纵向风速条件", longitudinalWindSpeedCheck, null, "当前场景未提供风速，暂按 AllowLongitudinalVentilation 作为工艺开关近似", "EnvironmentControlScenario", nameof(ResolveVentilationMode)),
                CreateDescriptor("mode.longitudinal.outdoorTempThreshold", "模式选择", "纵向室外温度阈值", longitudinalOutdoorTempThreshold, "°C", "LongVentLevelLimit + OutLowTempLimitDeviation", "DayAgeVentilationCurve + VentilationStrategyConfig", nameof(ResolveVentilationMode)),
                CreateDescriptor("mode.longitudinal.outdoorTempCheck", "模式选择", "纵向室外温度条件", longitudinalOutdoorTempCheck, null, "OutdoorTemperature > LongVentLevelLimit + OutLowTempLimitDeviation", "Scenario + DayAgeVentilationCurve + VentilationStrategyConfig", nameof(ResolveVentilationMode)),
                CreateDescriptor("mode.longitudinal.indoorTempThreshold", "模式选择", "纵向室内温度阈值", longitudinalIndoorTempThreshold, "°C", "ResolvedStartLongWindTemperature", "DayAgeTemperatureCurve + VentilationQuantityRectification", nameof(ResolveVentilationMode)),
                CreateDescriptor("mode.longitudinal.indoorTempCheck", "模式选择", "纵向室内温度条件", longitudinalIndoorTempCheck, null, "IndoorAverageTemperature >= ResolvedStartLongWindTemperature", "Scenario + DayAgeTemperatureCurve + VentilationQuantityRectification", nameof(ResolveVentilationMode)),
                CreateDescriptor("mode.current", "模式选择", "当前通风模式", ventilationMode, null, ventilationModeReason, "Scenario + resolved curves + ventilation strategy", nameof(ResolveVentilationMode)),

                CreateDescriptor("base.minVent.raw", "基础风量", "基础最小风量原值", minVentBaseRaw, "m3/h", "CurrentQuantity * Weight * RespiratoryTarget", "Scenario + DayAgeWeightCurve + DayAgeRespiratoryCapacityCurve", nameof(Compute)),
                CreateDescriptor("base.minVent.afterRespiratoryRect", "基础风量", "最小风量呼吸量修正后", minVentBaseAfterRespiratoryRect, "m3/h", "CurrentQuantity * Weight * (RespiratoryTarget + MiniRespiratoryCapacityRect)", "Scenario + DayAgeWeightCurve + DayAgeRespiratoryCapacityCurve + VentilationQuantityRectification", nameof(Compute)),
                CreateDescriptor("base.minVent.afterQuantityRect", "基础风量", "最小风量通风量修正后", minVentBaseAfterQuantityRect, "m3/h", "ResolvedMinVentilationBase + MiniVentilationQuantityRect", "resolved min ventilation base + VentilationQuantityRectification", nameof(Compute)),
                CreateDescriptor("base.minVent.hasPreviousFinalDemand", "基础风量", "是否存在上一周期最终风量", miniVentHasPreviousFinalDemand, null, "当前可视化验证未接入周期历史，固定为 false", "current visualization runtime", nameof(Compute)),
                CreateDescriptor("base.minVent.variationRatio", "基础风量", "最小通风变化量比例", miniVentVariationRatio, null, "MinVariation/MaxVariation linear rule by temperature delta", "VentilationStrategyConfig + resolved curves", nameof(ResolveMiniVentVariationRatio)),
                CreateDescriptor("base.transitional.raw", "基础风量", "过渡通风基础风量", transitionalBaseAirVolumeRaw, "m3/h", "TranVentMinValue + (TranVentMaxValue - TranVentMinValue) * (IndoorAvgTemp - TargetComfortTemp) / (LongVentLevelLimit - TargetComfortTemp)", "Scenario + DayAgeVentilationCurve + DayAgeTemperatureCurve", nameof(ResolveTransitionalBaseAirVolume)),
                CreateDescriptor("base.transitional.capped", "基础风量", "过渡通风限幅后风量", transitionalBaseAirVolumeCapped, "m3/h", "Min(TransitionalBaseAirVolume, MaxValueLimit)", "transitional base air volume + DayAgeVentilationCurve", nameof(CapAirVolume)),
                CreateDescriptor("base.transitional.hasPreviousFinalDemand", "过渡平滑", "是否存在上一周期最终风量", transitionalHasPreviousFinalDemand, null, "runtime previous final demand availability", "current visualization runtime", nameof(Compute), "当前运行时未接入上一周期最终风量，因此平滑链路会退化为直接使用当前目标风量。"),
                CreateDescriptor("base.transitional.requestedVariationRatio", "过渡平滑", "请求变化比例", transitionalRequestedVariationRatio, null, "Abs(TargetBaseAirVolume - PreviousFinalDemand) / PreviousFinalDemand", "transitional target + previous final demand", nameof(ResolveRequestedVariationRatio)),
                CreateDescriptor("base.transitional.clampedVariationRatio", "过渡平滑", "限幅后变化比例", transitionalClampedVariationRatio, null, "Clamp(RequestedVariationRatio, MinVariation, MaxVariation)", "transitional strategy + requested variation ratio", nameof(ResolveSmoothedAirVolume)),
                CreateDescriptor("base.transitional.smoothedAirVolume", "过渡平滑", "平滑后基础风量", transitionalSmoothedAirVolume, "m3/h", "PreviousFinalDemand * (1 +/- ClampedVariationRatio)", "transitional strategy + previous final demand + target air volume", nameof(ResolveSmoothedAirVolume)),
                CreateDescriptor("base.longitudinal.raw", "基础风量", "纵向通风基础风量", longitudinalBaseAirVolumeRaw, "m3/h", "SelectedLongitudinalLevel.LevelAirVolume", "LongitudinalVentilationConfig", nameof(ResolveLongitudinalLevel)),
                CreateDescriptor("base.longitudinal.capped", "基础风量", "纵向通风限幅后风量", longitudinalBaseAirVolumeCapped, "m3/h", "Min(LongitudinalBaseAirVolume, MaxValueLimit)", "longitudinal level + DayAgeVentilationCurve", nameof(CapAirVolume)),
                CreateDescriptor("base.current.raw", "基础风量", "当前模式基础风量", baseAirVolumeRaw, "m3/h", "switch(mode) => mini/transitional/longitudinal", "mode selection + resolved curves + levels", nameof(Compute)),
                CreateDescriptor("base.current.final", "基础风量", "当前模式最终基础风量", baseAirVolumeFinal, "m3/h", "mode-specific capped/floor result", "mode selection + resolved curves + levels", nameof(Compute)),

                CreateDescriptor("level.transitional.selectedName", "档位选择", "过渡档位名称", selectedTransitionalLevel?.LevelName, null, "select first matching air-volume range, fallback nearest midpoint", "TransitionalVentilationLevelConfig", nameof(ResolveTransitionalLevel)),
                CreateDescriptor("level.transitional.selectedSort", "档位选择", "过渡档位序号", selectedTransitionalLevel?.Sort, null, "SelectedTransitionalLevel.Sort", "TransitionalVentilationLevelConfig", nameof(ResolveTransitionalLevel)),
                CreateDescriptor("level.transitional.selectedMinAirVolume", "档位选择", "过渡档位最小风量", selectedTransitionalLevelMinAirVolume, "m3/h", "Min(SelectedTransitionalLevel.AirVolume)", "TransitionalVentilationLevelConfig", nameof(ResolveTransitionalLevel)),
                CreateDescriptor("level.transitional.selectedMaxAirVolume", "档位选择", "过渡档位最大风量", selectedTransitionalLevelMaxAirVolume, "m3/h", "Max(SelectedTransitionalLevel.AirVolume)", "TransitionalVentilationLevelConfig", nameof(ResolveTransitionalLevel)),
                CreateDescriptor("level.transitional.selectedMidAirVolume", "档位选择", "过渡档位中值风量", selectedTransitionalLevelMidAirVolume, "m3/h", "(MinAirVolume + MaxAirVolume) / 2", "TransitionalVentilationLevelConfig", nameof(CalculateTransitionalLevelMidpoint)),
                CreateDescriptor("level.transitional.controlPriority", "档位选择", "同档位调风优先级", airVolumeControlPriority, null, "VariableFan -> OpenDuration -> AlternateRunNum", "process document 1.3.5.4", nameof(Compute)),
                CreateDescriptor("level.transitional.upgradeDelaySeconds", "档位选择", "升档延时", upgradeDelaySeconds, "s", "AirVolumeChangeLimit.UpgradeDelayTime", "VentilationStrategyConfig", nameof(Compute)),
                CreateDescriptor("level.transitional.downgradeDelaySeconds", "档位选择", "降档延时", downgradeDelaySeconds, "s", "AirVolumeChangeLimit.DownGradeDelayTime", "VentilationStrategyConfig", nameof(Compute)),
                CreateDescriptor("level.longitudinal.selectedName", "档位选择", "纵向档位名称", selectedLongitudinalLevel?.LevelName, null, "select highest level where IndoorAvgTemp >= LongVentLevelLimit + StartTempDeviation", "LongitudinalVentilationConfig + DayAgeVentilationCurve", nameof(ResolveLongitudinalLevel)),
                CreateDescriptor("level.longitudinal.selectedAirVolume", "档位选择", "纵向档位风量", selectedLongitudinalLevel?.LevelAirVolume, "m3/h", "SelectedLongitudinalLevel.LevelAirVolume", "LongitudinalVentilationConfig", nameof(ResolveLongitudinalLevel)),
                CreateDescriptor("level.longitudinal.selectedStartTempDeviation", "档位选择", "纵向档位启动温差", selectedLongitudinalLevel?.StartTempDeviation, "°C", "SelectedLongitudinalLevel.StartTempDeviation", "LongitudinalVentilationConfig", nameof(ResolveLongitudinalLevel)),

                CreateDescriptor("gas.co2.ruleDayAgeActive", "GasCorrection", "CO2 rule day-age active", co2RuleDayAgeActive, null, "StartDayAge <= DayAge <= StopDayAge", "GasRuleConfiguration + current day-age", nameof(IsDayAgeInRange)),
                CreateDescriptor("gas.co2.ruleTimeActive", "GasCorrection", "CO2 rule time active", co2RuleTimeActive, null, "StartTime <= now <= StopTime", "GasRuleConfiguration + local runtime clock", nameof(IsTimeWindowActive), "Scenario does not yet provide current time, so this currently uses local machine time."),
                CreateDescriptor("gas.co2.upperLimit", "GasCorrection", "CO2 upper limit", co2UpperLimit, "ppm", "ResolvedCO2UpperLimit + UpperLimitDeviation", "DayAgeWeatherCurve + GasRuleConfiguration", nameof(Compute)),
                CreateDescriptor("gas.co2.lowerLimit", "GasCorrection", "CO2 lower limit", co2LowerLimit, "ppm", "ResolvedCO2LowerLimit + LowerLimitDeviation", "DayAgeWeatherCurve + GasRuleConfiguration", nameof(Compute)),
                CreateDescriptor("gas.co2.highTriggered", "GasCorrection", "CO2 high triggered", co2HighTriggered, null, "CO2 > CO2UpperLimit", "Scenario + gas rule + weather curve", nameof(Compute)),
                CreateDescriptor("gas.co2.lowTriggered", "GasCorrection", "CO2 low triggered", co2LowTriggered, null, "CO2 < CO2LowerLimit && mode != LongitudinalVentilation", "Scenario + gas rule + weather curve + mode", nameof(Compute)),
                CreateDescriptor("gas.co2.correctedAirVolume", "GasCorrection", "CO2 corrected air volume", co2AdjustedAirVolume, "m3/h", "base air volume * (1 +/- ratio)", "base air volume + CO2 gas rule", nameof(ResolveGasAdjustedAirVolume)),

                CreateDescriptor("gas.nh3.ruleDayAgeActive", "GasCorrection", "NH3 rule day-age active", nh3RuleDayAgeActive, null, "StartDayAge <= DayAge <= StopDayAge", "GasRuleConfiguration + current day-age", nameof(IsDayAgeInRange)),
                CreateDescriptor("gas.nh3.ruleTimeActive", "GasCorrection", "NH3 rule time active", nh3RuleTimeActive, null, "StartTime <= now <= StopTime", "GasRuleConfiguration + local runtime clock", nameof(IsTimeWindowActive), "Scenario does not yet provide current time, so this currently uses local machine time."),
                CreateDescriptor("gas.nh3.upperLimit", "GasCorrection", "NH3 upper limit", nh3UpperLimit, "ppm", "ResolvedNH3UpperLimit + UpperLimitDeviation", "DayAgeWeatherCurve + GasRuleConfiguration", nameof(Compute)),
                CreateDescriptor("gas.nh3.highTriggered", "GasCorrection", "NH3 high triggered", nh3HighTriggered, null, "NH3 > NH3UpperLimit", "Scenario + gas rule + weather curve", nameof(Compute)),
                CreateDescriptor("gas.nh3.correctedAirVolume", "GasCorrection", "NH3 corrected air volume", nh3AdjustedAirVolume, "m3/h", "base air volume * (1 + ratio)", "base air volume + NH3 gas rule", nameof(ResolveGasAdjustedAirVolume)),
                CreateDescriptor("gas.current.triggered", "GasCorrection", "Gas correction triggered", gasCorrectionTriggered, null, "CO2High || CO2Low || NH3High", "gas correction chain", nameof(Compute)),
                CreateDescriptor("gas.current.reason", "GasCorrection", "Gas correction reason", gasCorrectionReason, null, "CO2High / CO2Low / NH3High / None", "gas correction chain", nameof(Compute)),
                CreateDescriptor("gas.current.correctedAirVolume", "GasCorrection", "Gas corrected air volume", gasCorrectedAirVolume, "m3/h", "selected gas-corrected air volume", "gas correction chain", nameof(ResolveFinalDemandAirVolume)),

                CreateDescriptor("dehumidification.dayAgeActive", "Dehumidification", "Dehumidification day-age active", dehumidificationDayAgeActive, null, "StartDayAge <= DayAge <= StopDayAge", "DehumidificationConfig + current day-age", nameof(IsDayAgeInRange)),
                CreateDescriptor("dehumidification.timeActive", "Dehumidification", "Dehumidification time active", dehumidificationTimeActive, null, "StartTime <= now <= StopTime", "DehumidificationConfig + local runtime clock", nameof(IsTimeWindowActive), "Scenario does not yet provide current time, so this currently uses local machine time."),
                CreateDescriptor("dehumidification.humidityTriggered", "Dehumidification", "Humidity threshold triggered", dehumidificationHumidityTriggered, null, "HumidityDeviation >= StartDisposeHumidityDeviation", "Scenario + weather curve + dehumidification config", nameof(Compute)),
                CreateDescriptor("dehumidification.blockedByWetCurtain", "Dehumidification", "Blocked by wet curtain", dehumidificationBlockedByWetCurtain, null, "WHStopDisposeHumidity && WetCurtainActive", "Scenario + DehumidificationConfig", nameof(Compute)),
                CreateDescriptor("dehumidification.blockedByHeating", "Dehumidification", "Blocked by heating", dehumidificationBlockedByHeating, null, "UnderHeatStopDisposeHumidity && HeatingActive", "Scenario + DehumidificationConfig", nameof(Compute)),
                CreateDescriptor("dehumidification.triggered", "Dehumidification", "Dehumidification triggered", dehumidificationTriggered, null, "Enabled && age/time/humidity valid && !blocked && !gasCorrection", "dehumidification chain", nameof(Compute)),
                CreateDescriptor("dehumidification.correctedAirVolume", "Dehumidification", "Dehumidified air volume", dehumidifiedAirVolume, "m3/h", "base air volume * (1 + DisposeHumidityAirVolumeAdd)", "base air volume + dehumidification config", nameof(ResolveDehumidifiedAirVolume)),

                CreateDescriptor("finalDemand.airVolume", "FinalDemand", "Final demand air volume", finalDemandAirVolume, "m3/h", "gas corrected > dehumidified > base air volume", "base air volume + gas correction + dehumidification", nameof(ResolveFinalDemandAirVolume)),

                CreateDescriptor("negativePressure.transitional.target", "NegativePressure", "Transitional target pressure", transitionalTargetPressure, "Pa", "interpolate by outdoor temp or indoor-outdoor temp delta", "NegativePressure.Transitional + scenario temperatures", nameof(ResolveTransitionalTargetPressure)),
                CreateDescriptor("negativePressure.longitudinal.target", "NegativePressure", "Longitudinal target pressure", longitudinalTargetPressure, "Pa", "Longitudinal.TargetPressure", "NegativePressure.Longitudinal", nameof(Compute)),
                CreateDescriptor("negativePressure.current.target", "NegativePressure", "Current target pressure", currentTargetPressure, "Pa", "switch(mode) => transitional or longitudinal target pressure", "mode + negative pressure config", nameof(ResolveCurrentTargetPressure)),
                CreateDescriptor("negativePressure.current.deviation", "NegativePressure", "Current pressure deviation", pressureDeviation, "Pa", "Scenario.Pressure - TargetPressure", "Scenario + resolved pressure target", nameof(Compute)),
                CreateDescriptor("negativePressure.current.lowerBound", "NegativePressure", "Pressure lower bound", pressureLowerBound, "Pa", "TargetPressure - PressureHysteresis", "NegativePressureConfig", nameof(Compute)),
                CreateDescriptor("negativePressure.current.upperBound", "NegativePressure", "Pressure upper bound", pressureUpperBound, "Pa", "TargetPressure + PressureHysteresis", "NegativePressureConfig", nameof(Compute)),
                CreateDescriptor("negativePressure.current.needOpenInlet", "NegativePressure", "Need open inlet", pressureNeedsOpenInlet, null, "Pressure < LowerBound", "Scenario pressure + resolved pressure bounds", nameof(Compute)),
                CreateDescriptor("negativePressure.current.needCloseInlet", "NegativePressure", "Need close inlet", pressureNeedsCloseInlet, null, "Pressure > UpperBound", "Scenario pressure + resolved pressure bounds", nameof(Compute)),

                CreateDescriptor("mode.longitudinal.lowestStartTempDeviation", "ModeSelection", "Lowest longitudinal start deviation", lowestLongitudinalStartTempDeviation, "°C", "Min(LongitudinalLevel.StartTempDeviation)", "LongitudinalVentilationConfig", nameof(Compute)),
                CreateDescriptor("mode.longitudinal.exitIndoorTempThreshold", "ModeSelection", "Longitudinal exit temperature threshold", longitudinalExitIndoorTempThreshold, "°C", "LongVentLevelLimit + Min(StartTempDeviation) + ExitTempDeviation", "DayAgeVentilationCurve + longitudinal levels + strategy", nameof(Compute)),
                CreateDescriptor("mode.longitudinal.exitIndoorTempCheck", "ModeSelection", "Longitudinal exit check", longitudinalExitIndoorTempCheck, null, "IndoorAverageTemperature < exit threshold", "Scenario + resolved exit threshold", nameof(Compute), "Current runtime does not yet track previous ventilation mode, so this is a theoretical exit check.")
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
            ValueItems = CreateValueItems(key, value),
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
            string text => text,
            double number => number.ToString("0.###"),
            float number => number.ToString("0.###"),
            decimal number => number.ToString("0.###"),
            DateTimeOffset dto => dto.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss"),
            _ => value.ToString() ?? string.Empty
        };

    private static IReadOnlyList<ResolvedValueItemDescriptor> CreateValueItems(string key, object? value)
    {
        if (value is null || IsScalar(value.GetType()))
        {
            return Array.Empty<ResolvedValueItemDescriptor>();
        }

        if (key == "matched.respiratoryCurve" && value is DayAgeRespiratoryCurveEntry respiratoryCurve)
        {
            return
            [
                new ResolvedValueItemDescriptor
                {
                    Name = nameof(DayAgeRespiratoryCurveEntry.DayAge),
                    Value = respiratoryCurve.DayAge.ToString()
                }
            ];
        }

        var items = new List<ResolvedValueItemDescriptor>();
        FlattenValueItems(items, value, null);
        return items;
    }

    private static void FlattenValueItems(
        ICollection<ResolvedValueItemDescriptor> items,
        object? value,
        string? prefix)
    {
        if (value is null)
        {
            items.Add(new ResolvedValueItemDescriptor
            {
                Name = prefix ?? "Value",
                Value = "null"
            });
            return;
        }

        var type = value.GetType();
        if (IsScalar(type))
        {
            items.Add(new ResolvedValueItemDescriptor
            {
                Name = prefix ?? type.Name,
                Value = FormatValue(value)
            });
            return;
        }

        if (value is IEnumerable enumerable and not string)
        {
            var index = 0;
            foreach (var item in enumerable)
            {
                FlattenValueItems(items, item, $"{prefix ?? "Item"}[{index}]");
                index++;
            }

            if (index == 0)
            {
                items.Add(new ResolvedValueItemDescriptor
                {
                    Name = prefix ?? "Items",
                    Value = "(empty)"
                });
            }

            return;
        }

        foreach (var property in type.GetProperties().Where(property => property.CanRead))
        {
            var propertyValue = property.GetValue(value);
            var propertyName = string.IsNullOrEmpty(prefix)
                ? property.Name
                : $"{prefix}.{property.Name}";
            FlattenValueItems(items, propertyValue, propertyName);
        }
    }

    private static bool IsScalar(Type type)
    {
        var actualType = Nullable.GetUnderlyingType(type) ?? type;
        return actualType.IsPrimitive
            || actualType.IsEnum
            || actualType == typeof(string)
            || actualType == typeof(decimal)
            || actualType == typeof(DateTime)
            || actualType == typeof(DateTimeOffset)
            || actualType == typeof(TimeSpan)
            || actualType == typeof(Guid);
    }

    private static DayAgeTemperatureCurveEntry InterpolateTemperatureCurve(
        DayAgeTemperatureCurveEntry lower,
        DayAgeTemperatureCurveEntry upper,
        double ratio) =>
        new()
        {
            DayAge = InterpolateDayAge(lower.DayAge, upper.DayAge, ratio),
            TargetTemperature = InterpolateDouble(lower.TargetTemperature, upper.TargetTemperature, ratio),
            ComfortTemperature = InterpolateDouble(lower.ComfortTemperature, upper.ComfortTemperature, ratio),
            LowAlarmTemperature = InterpolateDouble(lower.LowAlarmTemperature, upper.LowAlarmTemperature, ratio),
            UpperAlarmTemperature = InterpolateDouble(lower.UpperAlarmTemperature, upper.UpperAlarmTemperature, ratio),
            LongUpperAlarmTemperature = InterpolateDouble(lower.LongUpperAlarmTemperature, upper.LongUpperAlarmTemperature, ratio),
            StartHeatingTemperature = InterpolateDouble(lower.StartHeatingTemperature, upper.StartHeatingTemperature, ratio),
            StartLongWindTemperature = InterpolateDouble(lower.StartLongWindTemperature, upper.StartLongWindTemperature, ratio),
            StartRefrigerationTemperature = InterpolateDouble(lower.StartRefrigerationTemperature, upper.StartRefrigerationTemperature, ratio)
        };

    private static DayAgeWeatherCurveEntry InterpolateWeatherCurve(
        DayAgeWeatherCurveEntry lower,
        DayAgeWeatherCurveEntry upper,
        double ratio) =>
        new()
        {
            DayAge = InterpolateDayAge(lower.DayAge, upper.DayAge, ratio),
            HumidityHeatCompCoefficient = InterpolateDouble(lower.HumidityHeatCompCoefficient, upper.HumidityHeatCompCoefficient, ratio),
            AirCoolingCompCoefficient = InterpolateDouble(lower.AirCoolingCompCoefficient, upper.AirCoolingCompCoefficient, ratio),
            CO2UpperLimit = InterpolateInt(lower.CO2UpperLimit, upper.CO2UpperLimit, ratio),
            CO2LowerLimit = InterpolateInt(lower.CO2LowerLimit, upper.CO2LowerLimit, ratio),
            NH3UpperLimit = InterpolateInt(lower.NH3UpperLimit, upper.NH3UpperLimit, ratio),
            HeatStressIndex = InterpolateDouble(lower.HeatStressIndex, upper.HeatStressIndex, ratio),
            TargetHumidity = InterpolateDouble(lower.TargetHumidity, upper.TargetHumidity, ratio)
        };

    private static DayAgeVentilationCurveEntry InterpolateVentilationCurve(
        DayAgeVentilationCurveEntry lower,
        DayAgeVentilationCurveEntry upper,
        double ratio) =>
        new()
        {
            DayAge = InterpolateDayAge(lower.DayAge, upper.DayAge, ratio),
            TranVentMinValue = InterpolateInt(lower.TranVentMinValue, upper.TranVentMinValue, ratio),
            TranVentMaxValue = InterpolateInt(lower.TranVentMaxValue, upper.TranVentMaxValue, ratio),
            MaxValueLimit = InterpolateInt(lower.MaxValueLimit, upper.MaxValueLimit, ratio),
            LongVentLevelLimit = InterpolateInt(lower.LongVentLevelLimit, upper.LongVentLevelLimit, ratio)
        };

    private static DayAgeWeightCurveEntry InterpolateWeightCurve(
        DayAgeWeightCurveEntry lower,
        DayAgeWeightCurveEntry upper,
        double ratio) =>
        new()
        {
            DayAge = InterpolateDayAge(lower.DayAge, upper.DayAge, ratio),
            Weight = InterpolateDouble(lower.Weight, upper.Weight, ratio)
        };

    private static DayAgeRespiratoryCurveEntry InterpolateRespiratoryCurve(
        DayAgeRespiratoryCurveEntry lower,
        DayAgeRespiratoryCurveEntry upper,
        double ratio)
    {
        if (lower.Points.Count != upper.Points.Count)
        {
            return ratio <= 0.5 ? lower : upper;
        }

        var points = new List<OutdoorRespiratoryPoint>(lower.Points.Count);
        for (var i = 0; i < lower.Points.Count; i++)
        {
            var lowerPoint = lower.Points[i];
            var upperPoint = upper.Points[i];
            if (lowerPoint.OutdoorTemp != upperPoint.OutdoorTemp)
            {
                return ratio <= 0.5 ? lower : upper;
            }

            points.Add(new OutdoorRespiratoryPoint
            {
                OutdoorTemp = lowerPoint.OutdoorTemp,
                TargetValue = InterpolateDouble(lowerPoint.TargetValue, upperPoint.TargetValue, ratio)
            });
        }

        return new DayAgeRespiratoryCurveEntry
        {
            DayAge = InterpolateDayAge(lower.DayAge, upper.DayAge, ratio),
            Points = points
        };
    }

    private static int InterpolateDayAge(int lower, int upper, double ratio) =>
        InterpolateInt(lower, upper, ratio);

    private static int InterpolateInt(int lower, int upper, double ratio) =>
        (int)Math.Round(InterpolateDouble(lower, upper, ratio), MidpointRounding.AwayFromZero);

    private static double InterpolateDouble(double lower, double upper, double ratio) =>
        lower + ((upper - lower) * ratio);

    private static string ResolveVentilationMode(
        bool longitudinalCandidate,
        double? indoorAverageTemperature,
        double? comfortTemperature)
    {
        if (longitudinalCandidate)
        {
            return "LongitudinalVentilation";
        }

        if (indoorAverageTemperature is not null && comfortTemperature is not null && indoorAverageTemperature <= comfortTemperature)
        {
            return "MiniVentilation";
        }

        return "TransitionalVentilation";
    }

    private static string ResolveVentilationModeReason(
        string mode,
        bool longitudinalWindSpeedCheck,
        bool longitudinalOutdoorTempCheck,
        bool longitudinalIndoorTempCheck,
        double? indoorAverageTemperature,
        double? comfortTemperature) =>
        mode switch
        {
            "LongitudinalVentilation" => $"纵向候选成立: 风速条件={longitudinalWindSpeedCheck}, 室外温度条件={longitudinalOutdoorTempCheck}, 室内温度条件={longitudinalIndoorTempCheck}",
            "MiniVentilation" => $"室内均温 {FormatNullableNumber(indoorAverageTemperature)} <= 舒适温度 {FormatNullableNumber(comfortTemperature)}",
            _ => $"未满足纵向条件，且室内均温 {FormatNullableNumber(indoorAverageTemperature)} > 舒适温度 {FormatNullableNumber(comfortTemperature)}"
        };

    private static GasRuleConfiguration? FindGasRule(
        IReadOnlyList<GasRuleConfiguration> gasRules,
        string gasType) =>
        gasRules.FirstOrDefault(rule => string.Equals(rule.GasType, gasType, StringComparison.OrdinalIgnoreCase));

    private static bool IsDayAgeInRange(int dayAge, int? startDayAge, int? stopDayAge)
    {
        if (startDayAge is not null && dayAge < startDayAge.Value)
        {
            return false;
        }

        if (stopDayAge is not null && dayAge > stopDayAge.Value)
        {
            return false;
        }

        return true;
    }

    private static bool IsTimeWindowActive(string? startTime, string? stopTime, TimeSpan currentTime)
    {
        var hasStart = TryParseClockTime(startTime, out var start);
        var hasStop = TryParseClockTime(stopTime, out var stop);

        if (!hasStart && !hasStop)
        {
            return true;
        }

        if (!hasStart)
        {
            return currentTime <= stop;
        }

        if (!hasStop)
        {
            return currentTime >= start;
        }

        return start <= stop
            ? currentTime >= start && currentTime <= stop
            : currentTime >= start || currentTime <= stop;
    }

    private static bool TryParseClockTime(string? value, out TimeSpan result) =>
        TimeSpan.TryParseExact(
            value,
            @"hh\:mm",
            CultureInfo.InvariantCulture,
            out result);

    private static double? ResolveMiniVentVariationRatio(
        double? temperatureToComfortDelta,
        double minTempChange,
        int minVariation,
        int maxVariation,
        int? longVentLevelLimit,
        double? comfortTemperature)
    {
        if (temperatureToComfortDelta is null || longVentLevelLimit is null || comfortTemperature is null)
        {
            return null;
        }

        var absoluteDelta = Math.Abs(temperatureToComfortDelta.Value);
        if (absoluteDelta <= minTempChange)
        {
            return minVariation / 100.0;
        }

        double availableRange = (longVentLevelLimit.Value - comfortTemperature.Value) - minTempChange;
        if (availableRange <= 0)
        {
            return maxVariation / 100.0;
        }

        double interpolatedVariation = minVariation
            + ((maxVariation - minVariation) * (absoluteDelta - minTempChange) / availableRange);

        return Clamp(interpolatedVariation, minVariation, maxVariation) / 100.0;
    }

    private static double? ResolveTransitionalBaseAirVolume(
        int? tranVentMinValue,
        int? tranVentMaxValue,
        double? indoorAverageTemperature,
        double? comfortTemperature,
        int? longVentLevelLimit)
    {
        if (tranVentMinValue is null || tranVentMaxValue is null || indoorAverageTemperature is null || comfortTemperature is null || longVentLevelLimit is null)
        {
            return null;
        }

        var denominator = longVentLevelLimit.Value - comfortTemperature.Value;
        if (denominator <= 0)
        {
            return tranVentMinValue.Value;
        }

        var ratio = Clamp((indoorAverageTemperature.Value - comfortTemperature.Value) / denominator, 0, 1);
        return tranVentMinValue.Value + ((tranVentMaxValue.Value - tranVentMinValue.Value) * ratio);
    }

    private static double? CapAirVolume(double? airVolume, int? maxValueLimit) =>
        airVolume is null
            ? null
            : maxValueLimit is null
                ? airVolume
                : Math.Min(airVolume.Value, maxValueLimit.Value);

    private static double? ResolveGasAdjustedAirVolume(
        double? baseAirVolume,
        bool increaseTriggered,
        int? increasePercent,
        bool reductionTriggered,
        int? reductionPercent)
    {
        if (baseAirVolume is null)
        {
            return null;
        }

        if (increaseTriggered && increasePercent is not null)
        {
            return baseAirVolume.Value * (1 + (increasePercent.Value / 100.0));
        }

        if (reductionTriggered && reductionPercent is not null)
        {
            return baseAirVolume.Value * (1 - (reductionPercent.Value / 100.0));
        }

        return baseAirVolume;
    }

    private static double? ResolveDehumidifiedAirVolume(
        double? baseAirVolume,
        bool triggered,
        int addPercent) =>
        !triggered || baseAirVolume is null
            ? null
            : baseAirVolume.Value * (1 + (addPercent / 100.0));

    private static double? ResolveFinalDemandAirVolume(
        double? baseAirVolume,
        double? gasCorrectedAirVolume,
        bool gasTriggered,
        double? dehumidifiedAirVolume,
        bool dehumidificationTriggered) =>
        gasTriggered
            ? gasCorrectedAirVolume
            : dehumidificationTriggered
                ? dehumidifiedAirVolume
                : baseAirVolume;

    private static double? ResolveRequestedVariationRatio(
        double? targetAirVolume,
        double? previousFinalDemand)
    {
        if (targetAirVolume is null || previousFinalDemand is null || previousFinalDemand.Value <= 0)
        {
            return null;
        }

        return Math.Abs(targetAirVolume.Value - previousFinalDemand.Value) / previousFinalDemand.Value;
    }

    private static double? ResolveSmoothedAirVolume(
        double? targetAirVolume,
        double? previousFinalDemand,
        int minVariationPercent,
        int maxVariationPercent)
    {
        if (targetAirVolume is null)
        {
            return null;
        }

        if (previousFinalDemand is null || previousFinalDemand.Value <= 0)
        {
            return targetAirVolume;
        }

        var requestedVariationRatio = ResolveRequestedVariationRatio(targetAirVolume, previousFinalDemand);
        if (requestedVariationRatio is null)
        {
            return targetAirVolume;
        }

        var clampedVariationRatio = Clamp(
            requestedVariationRatio.Value,
            minVariationPercent / 100.0,
            maxVariationPercent / 100.0);

        return targetAirVolume >= previousFinalDemand
            ? previousFinalDemand.Value * (1 + clampedVariationRatio)
            : previousFinalDemand.Value * (1 - clampedVariationRatio);
    }

    private static TransitionalVentilationLevelConfiguration? ResolveTransitionalLevel(
        IReadOnlyList<TransitionalVentilationLevelConfiguration> levels,
        double? targetAirVolume)
    {
        if (levels.Count == 0 || targetAirVolume is null)
        {
            return null;
        }

        var ordered = levels.OrderBy(item => item.Sort).ToList();
        var matching = ordered.FirstOrDefault(level =>
        {
            if (level.AirVolume.Count == 0)
            {
                return false;
            }

            var min = level.AirVolume.Min();
            var max = level.AirVolume.Max();
            return targetAirVolume >= min && targetAirVolume <= max;
        });

        if (matching is not null)
        {
            return matching;
        }

        return ordered
            .OrderBy(level => Math.Abs(CalculateTransitionalLevelMidpoint(level) - targetAirVolume.Value))
            .ThenBy(level => level.Sort)
            .First();
    }

    private static double CalculateTransitionalLevelMidpoint(TransitionalVentilationLevelConfiguration level)
    {
        if (level.AirVolume.Count == 0)
        {
            return 0;
        }

        return (level.AirVolume.Min() + level.AirVolume.Max()) / 2.0;
    }

    private static LongitudinalVentilationLevelConfiguration? ResolveLongitudinalLevel(
        IReadOnlyList<LongitudinalVentilationLevelConfiguration> levels,
        double? indoorAverageTemperature,
        int? longVentLevelLimit)
    {
        if (levels.Count == 0 || indoorAverageTemperature is null || longVentLevelLimit is null)
        {
            return null;
        }

        var eligibleLevels = levels
            .Where(level => indoorAverageTemperature >= longVentLevelLimit + level.StartTempDeviation)
            .OrderBy(level => level.LevelAirVolume)
            .ToList();

        if (eligibleLevels.Count > 0)
        {
            return eligibleLevels.Last();
        }

        return levels
            .OrderBy(level => Math.Abs((longVentLevelLimit.Value + level.StartTempDeviation) - indoorAverageTemperature.Value))
            .ThenBy(level => level.LevelAirVolume)
            .First();
    }

    private static double Clamp(double value, double min, double max) =>
        Math.Max(min, Math.Min(max, value));

    private static double? ResolveTransitionalTargetPressure(
        TransitionalNegativePressureConfiguration configuration,
        double? outdoorTemperature,
        double? indoorAverageTemperature)
    {
        if (!configuration.IsActive)
        {
            return null;
        }

        var useTemperatureDifference = string.Equals(
            configuration.PerformanceMode,
            "TemperatureDifference",
            StringComparison.OrdinalIgnoreCase);

        if (useTemperatureDifference)
        {
            if (indoorAverageTemperature is null || outdoorTemperature is null)
            {
                return null;
            }

            return InterpolateByRange(
                indoorAverageTemperature.Value - outdoorTemperature.Value,
                configuration.LowTempDiff,
                configuration.LowTempDiffPressure,
                configuration.HighTempDiff,
                configuration.HighTempDiffPressure);
        }

        if (outdoorTemperature is null)
        {
            return null;
        }

        return InterpolateByRange(
            outdoorTemperature.Value,
            configuration.LowTemp,
            configuration.LowTempPressure,
            configuration.HighTemp,
            configuration.HighTempPressure);
    }

    private static double? ResolveCurrentTargetPressure(
        string ventilationMode,
        bool transitionalPressureActive,
        double? transitionalTargetPressure,
        double? longitudinalTargetPressure) =>
        ventilationMode switch
        {
            "LongitudinalVentilation" => longitudinalTargetPressure,
            "TransitionalVentilation" when transitionalPressureActive => transitionalTargetPressure,
            _ => null
        };

    private static double InterpolateByRange(
        double currentValue,
        double lowPoint,
        double lowValue,
        double highPoint,
        double highValue)
    {
        if (Math.Abs(highPoint - lowPoint) < double.Epsilon)
        {
            return lowValue;
        }

        var ratio = Clamp((currentValue - lowPoint) / (highPoint - lowPoint), 0, 1);
        return lowValue + ((highValue - lowValue) * ratio);
    }

    private static string FormatNullableNumber(double? value) =>
        value?.ToString("0.###") ?? "null";

    private static T? SelectByDayAge<T>(
        IReadOnlyList<T> items,
        int dayAge,
        Func<T, int> dayAgeSelector,
        DayAgeSelectionMode mode = DayAgeSelectionMode.MaxBelowOrEqual,
        Func<T, T, double, T>? interpolator = null)
        where T : class
        => SelectByNumeric(items, dayAge, item => (double)dayAgeSelector(item), mode, interpolator);

    private static T? SelectByNumeric<T>(
        IReadOnlyList<T> items,
        double targetValue,
        Func<T, double> valueSelector,
        DayAgeSelectionMode mode,
        Func<T, T, double, T>? interpolator = null)
        where T : class
    {
        if (items.Count == 0)
        {
            return null;
        }

        var ordered = items
            .OrderBy(valueSelector)
            .ToList();

        return mode switch
        {
            DayAgeSelectionMode.Nearest => FindNearest(ordered, targetValue, valueSelector),
            DayAgeSelectionMode.MaxBelowOrEqual => ordered
                .Where(item => valueSelector(item) <= targetValue)
                .OrderByDescending(valueSelector)
                .FirstOrDefault()
                ?? FindNearest(ordered, targetValue, valueSelector),
            DayAgeSelectionMode.MinAboveOrEqual => ordered
                .Where(item => valueSelector(item) >= targetValue)
                .OrderBy(valueSelector)
                .FirstOrDefault()
                ?? FindNearest(ordered, targetValue, valueSelector),
            DayAgeSelectionMode.LinearInterpolation => SelectByLinearInterpolation(ordered, targetValue, valueSelector, interpolator),
            _ => FindNearest(ordered, targetValue, valueSelector)
        };
    }

    private static T SelectByLinearInterpolation<T>(
        IReadOnlyList<T> ordered,
        double targetValue,
        Func<T, double> valueSelector,
        Func<T, T, double, T>? interpolator)
        where T : class
    {
        var exact = ordered.FirstOrDefault(item => valueSelector(item) == targetValue);
        if (exact is not null)
        {
            return exact;
        }

        var lower = ordered
            .Where(item => valueSelector(item) <= targetValue)
            .OrderByDescending(valueSelector)
            .FirstOrDefault();
        var upper = ordered
            .Where(item => valueSelector(item) >= targetValue)
            .OrderBy(valueSelector)
            .FirstOrDefault();

        if (lower is null || upper is null)
        {
            return FindNearest(ordered, targetValue, valueSelector);
        }

        var lowerValue = valueSelector(lower);
        var upperValue = valueSelector(upper);

        if (lowerValue == upperValue || interpolator is null)
        {
            return FindNearest(ordered, targetValue, valueSelector);
        }

        var ratio = (targetValue - lowerValue) / (upperValue - lowerValue);
        return interpolator(lower, upper, ratio);
    }

    private static T FindNearest<T>(IReadOnlyList<T> ordered, double targetValue, Func<T, double> valueSelector)
        where T : class =>
        ordered
            .OrderBy(item => Math.Abs(valueSelector(item) - targetValue))
            .ThenBy(valueSelector)
            .First();
}
