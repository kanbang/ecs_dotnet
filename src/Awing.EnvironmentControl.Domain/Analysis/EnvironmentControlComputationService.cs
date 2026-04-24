using System.Collections;
using System.Globalization;
using Awing.EnvironmentControl.Domain.Decisions.Shared;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Controllers;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Analysis;

/// <summary>
/// 面向审阅与分析的计算服务。
/// 它复用 Domain 中的曲线解析器和档位解析器，把控制规则拆成更便于人工核对的离散结果。
/// </summary>
public sealed class EnvironmentControlComputationService
{
    private readonly IEnvironmentControlService _controlService = new EnvironmentControlService();

    /// <summary>
    /// 按日龄解析温度曲线。
    /// 该结果更适合审阅和分析，不应直接作为运行态控制真值使用。
    /// </summary>
    public DayAgeTemperatureCurveEntry? ResolveTemperatureCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        VentilationCurveResolver.ResolveTemperatureCurve(configuration, dayAge, mode);

    /// <summary>
    /// 按日龄解析天气曲线。
    /// </summary>
    public DayAgeWeatherCurveEntry? ResolveWeatherCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        VentilationCurveResolver.ResolveWeatherCurve(configuration, dayAge, mode);

    /// <summary>
    /// 按日龄解析通风曲线。
    /// </summary>
    public DayAgeVentilationCurveEntry? ResolveVentilationCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        VentilationCurveResolver.ResolveVentilationCurve(configuration, dayAge, mode);

    /// <summary>
    /// 按日龄解析体重曲线。
    /// </summary>
    public DayAgeWeightCurveEntry? ResolveWeightCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        VentilationCurveResolver.ResolveWeightCurve(configuration, dayAge, mode);

    /// <summary>
    /// 按日龄解析呼吸量曲线。
    /// </summary>
    public DayAgeRespiratoryCurveEntry? ResolveRespiratoryCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        VentilationCurveResolver.ResolveRespiratoryCurve(configuration, dayAge, mode);

    /// <summary>
    /// 在已命中的呼吸量曲线上继续按室外温度选取具体点。
    /// 如果输入不足，则退化为首点，方便分析界面仍能展示一份参照值。
    /// </summary>
    public OutdoorRespiratoryPoint? ResolveRespiratoryPointByCurve(
        DayAgeRespiratoryCurveEntry? curve,
        double? outdoorTemperature,
        DayAgeSelectionMode mode)
    {
        if (curve is null || curve.Points.Count == 0 || outdoorTemperature is null)
        {
            return curve?.Points.FirstOrDefault();
        }

        return VentilationCurveResolver.ResolveRespiratoryPoint(curve, outdoorTemperature, mode);
    }

    /// <summary>
    /// 一步完成“按日龄命中呼吸量曲线，再按室外温度选点”。
    /// </summary>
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

    /// <summary>
    /// 基于统一输入对象生成一份可审阅的离散计算结果。
    /// 它会先调用统一控制服务拿到当前真值，再补充面向审阅的解释性中间量。
    /// </summary>
    public EnvironmentControlComputationResult Compute(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput snapshot)
    {
        var truth = BuildControlTruth(configuration, snapshot);
        var analysis = BuildAnalysisSnapshot(configuration, snapshot, truth);
        var profile = BuildVentilationProfile(analysis);

        return new EnvironmentControlComputationResult
        {
            Input = snapshot,
            VentilationProfile = profile,
            Values = BuildResolvedValueDescriptors(snapshot, analysis)
        };
    }

    private static ComputationAnalysisSnapshot BuildAnalysisSnapshot(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput snapshot,
        ControlTruth truth)
    {
        var context = truth.Context;
        var decision = truth.Decision;
        var ventilation = configuration.Ventilation;
        var longitudinalStrategy = ventilation.Strategy.LongitudinalVentilation;

        var dayAge = snapshot.EffectiveDayAge(configuration);
        var currentQuantity = snapshot.EffectiveCurrentQuantity(configuration);

        var activeTemperature = context.TemperatureCurve;
        var activeWeather = context.WeatherCurve;
        var activeVentilation = context.VentilationCurve;
        var activeRespiratoryCurve = context.RespiratoryCurve;
        var activeWeight = context.WeightCurve;
        var activeRespiratoryPoint = context.RespiratoryPoint;

        double? weight = activeWeight?.Weight;
        double? respiratoryTarget = activeRespiratoryPoint?.TargetValue;
        double? totalLiveWeight = weight is null ? null : currentQuantity * weight.Value;
        double? minVentBaseRaw = context.MinimumVentilationBaseRaw;
        double? minVentBaseAfterRespiratoryRect = context.MinimumVentilationBaseAfterRespiratoryRect;
        double? minVentBaseAfterQuantityRect = context.MinimumVentilationBase;
        double? resolvedMinVentilationBase = context.MinimumVentilationBase;

        double? resolvedComfortTemperature = context.ComfortTemperature;
        double? resolvedStartLongWindTemperature = context.StartLongWindTemperature;
        int? resolvedTranVentMinValue = context.TransitionalMinAirVolume;
        int? resolvedTranVentMaxValue = context.TransitionalMaxAirVolume;
        int? resolvedMaxValueLimit = context.MaxAirVolumeLimit;
        int? resolvedLongVentLevelLimit = context.LongitudinalLevelLimitTemperature;
        double? humidityDeviation = context.TargetHumidity is null || snapshot.Humidity is null
            ? null
            : snapshot.Humidity.Value - context.TargetHumidity.Value;
        double? temperatureToComfortDelta = resolvedComfortTemperature is null || snapshot.IndoorAvgTemp is null
            ? null
            : snapshot.IndoorAvgTemp.Value - resolvedComfortTemperature.Value;
        double? temperatureToLongitudinalDelta = resolvedStartLongWindTemperature is null || snapshot.IndoorAvgTemp is null
            ? null
            : snapshot.IndoorAvgTemp.Value - resolvedStartLongWindTemperature.Value;

        var shouldDehumidify = snapshot.AllowDehumidification
            && ventilation.Dehumidification.EnabledStatus
            && snapshot.HumiditySensorAvailable
            && humidityDeviation is not null
            && humidityDeviation.Value >= ventilation.Dehumidification.StartDisposeHumidityDeviation;

        var co2Exceeded = activeWeather is not null && snapshot.CO2 is not null && snapshot.CO2 > activeWeather.CO2UpperLimit;
        var nh3Exceeded = activeWeather is not null && snapshot.NH3 is not null && snapshot.NH3 > activeWeather.NH3UpperLimit;
        var currentClockTime = snapshot.Timestamp.TimeOfDay;
        var modeAnalysis = BuildModeAnalysis(
            configuration,
            snapshot,
            longitudinalStrategy,
            resolvedStartLongWindTemperature,
            resolvedComfortTemperature);
        var baseAirVolumeAnalysis = BuildBaseAirVolumeAnalysis(
            configuration,
            snapshot,
            context,
            decision,
            ventilation,
            resolvedTranVentMinValue,
            resolvedTranVentMaxValue,
            resolvedStartLongWindTemperature,
            resolvedComfortTemperature,
            resolvedMaxValueLimit,
            minVentBaseAfterQuantityRect,
            modeAnalysis.VentilationMode);
        var gasAnalysis = BuildGasAnalysis(
            snapshot,
            context,
            ventilation,
            dayAge,
            currentClockTime,
            modeAnalysis.VentilationMode,
            decision.BaseAirVolume);
        var dehumidificationAnalysis = BuildDehumidificationAnalysis(
            snapshot,
            ventilation,
            dayAge,
            currentClockTime,
            humidityDeviation,
            gasAnalysis.GasCorrectionTriggered,
            decision.BaseAirVolume);
        var longitudinalExitAnalysis = BuildLongitudinalExitAnalysis(
            snapshot,
            ventilation,
            resolvedStartLongWindTemperature);
        var pressureAnalysis = BuildPressureAnalysis(
            snapshot,
            ventilation,
            modeAnalysis.VentilationMode);

        return new ComputationAnalysisSnapshot(
            truth,
            dayAge,
            currentQuantity,
            new CurveMatchAnalysis(
                activeTemperature,
                activeWeather,
                activeVentilation,
                activeRespiratoryCurve,
                activeWeight,
                activeRespiratoryPoint),
            new ResolvedInputAnalysis(
                weight,
                respiratoryTarget,
                totalLiveWeight,
                minVentBaseRaw,
                minVentBaseAfterRespiratoryRect,
                minVentBaseAfterQuantityRect,
                resolvedMinVentilationBase,
                resolvedComfortTemperature,
                resolvedStartLongWindTemperature,
                resolvedTranVentMinValue,
                resolvedTranVentMaxValue,
                resolvedMaxValueLimit,
                resolvedLongVentLevelLimit,
                humidityDeviation,
                temperatureToComfortDelta,
                temperatureToLongitudinalDelta),
            new DecisionCheckAnalysis(
                shouldDehumidify,
                co2Exceeded,
                nh3Exceeded),
            modeAnalysis,
            baseAirVolumeAnalysis,
            gasAnalysis,
            dehumidificationAnalysis,
            decision.FinalDemandAirVolume,
            longitudinalExitAnalysis,
            pressureAnalysis);
    }

    private static ModeAnalysis BuildModeAnalysis(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput snapshot,
        LongitudinalVentilationStrategy longitudinalStrategy,
        double? resolvedStartLongWindTemperature,
        double? resolvedComfortTemperature)
    {
        var firstLongitudinalLevel = configuration.Ventilation.LongitudinalLevels
            .OrderBy(item => VentilationLevelResolver.ExtractLevelIndex(item.LevelName))
            .FirstOrDefault();
        var longitudinalWindSpeedCheck = snapshot.WindSpeed is not null && snapshot.WindSpeed > longitudinalStrategy.MinWindSpeedLimit;
        var longitudinalOutdoorTempThreshold = resolvedStartLongWindTemperature is null
            ? null
            : resolvedStartLongWindTemperature + longitudinalStrategy.OutLowTempLimitDeviation;
        var longitudinalOutdoorTempCheck = longitudinalOutdoorTempThreshold is not null
            && snapshot.OutdoorTemp is not null
            && snapshot.OutdoorTemp > longitudinalOutdoorTempThreshold;
        var longitudinalIndoorLowLimitThreshold = longitudinalStrategy.LowIndoorAvgTemp;
        var longitudinalIndoorLowLimitCheck = snapshot.IndoorAvgTemp is not null
            && snapshot.IndoorAvgTemp > longitudinalIndoorLowLimitThreshold;
        var longitudinalIndoorTempThreshold = resolvedStartLongWindTemperature is not null && firstLongitudinalLevel is not null
            ? resolvedStartLongWindTemperature + firstLongitudinalLevel.StartTempDeviation
            : null;
        var longitudinalIndoorTempCheck = longitudinalIndoorTempThreshold is not null
            && snapshot.IndoorAvgTemp is not null
            && snapshot.IndoorAvgTemp > longitudinalIndoorTempThreshold;
        var longitudinalCandidate = snapshot.AllowLongitudinalVentilation
            && longitudinalWindSpeedCheck
            && longitudinalOutdoorTempCheck
            && longitudinalIndoorLowLimitCheck
            && longitudinalIndoorTempCheck;
        var ventilationMode = ResolveVentilationMode(
            longitudinalCandidate,
            snapshot.IndoorAvgTemp,
            resolvedComfortTemperature);
        var ventilationModeReason = ResolveVentilationModeReason(
            ventilationMode,
            longitudinalWindSpeedCheck,
            longitudinalOutdoorTempCheck,
            longitudinalIndoorTempCheck && longitudinalIndoorLowLimitCheck,
            snapshot.IndoorAvgTemp,
            resolvedComfortTemperature);

        return new ModeAnalysis(
            firstLongitudinalLevel,
            longitudinalWindSpeedCheck,
            longitudinalOutdoorTempThreshold,
            longitudinalOutdoorTempCheck,
            longitudinalIndoorLowLimitThreshold,
            longitudinalIndoorLowLimitCheck,
            longitudinalIndoorTempThreshold,
            longitudinalIndoorTempCheck,
            longitudinalCandidate,
            ventilationMode,
            ventilationModeReason);
    }

    private static BaseAirVolumeAnalysis BuildBaseAirVolumeAnalysis(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput snapshot,
        ResolvedVentilationContext context,
        VentilationDecision decision,
        VentilationBusinessConfiguration ventilation,
        int? resolvedTranVentMinValue,
        int? resolvedTranVentMaxValue,
        double? resolvedStartLongWindTemperature,
        double? resolvedComfortTemperature,
        int? resolvedMaxValueLimit,
        double? minVentBaseAfterQuantityRect,
        string ventilationMode)
    {
        double? miniVentVariationRatio = null;
        var miniVentHasPreviousFinalDemand = false;

        var transitionalBaseAirVolumeRaw = ResolveTransitionalBaseAirVolume(
            resolvedTranVentMinValue,
            resolvedTranVentMaxValue,
            snapshot.IndoorAvgTemp,
            resolvedComfortTemperature,
            resolvedStartLongWindTemperature);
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

        var selectedLongitudinalLevel = VentilationLevelResolver.ResolveLongitudinalLevelByTemperature(
            configuration,
            context,
            snapshot.IndoorAvgTemp);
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
            _ => minVentBaseAfterQuantityRect
        };

        var selectedTransitionalLevel = decision.ExecutionTarget.TransitionalLevel;
        int? selectedTransitionalLevelMinAirVolume = selectedTransitionalLevel is null ? null : selectedTransitionalLevel.AirVolume.DefaultIfEmpty().Min();
        int? selectedTransitionalLevelMaxAirVolume = selectedTransitionalLevel is null ? null : selectedTransitionalLevel.AirVolume.DefaultIfEmpty().Max();
        double? selectedTransitionalLevelMidAirVolume = selectedTransitionalLevel is null
            ? null
            : CalculateTransitionalLevelMidpoint(selectedTransitionalLevel);

        return new BaseAirVolumeAnalysis(
            miniVentVariationRatio,
            miniVentHasPreviousFinalDemand,
            transitionalBaseAirVolumeRaw,
            transitionalBaseAirVolumeCapped,
            transitionalHasPreviousFinalDemand,
            transitionalRequestedVariationRatio,
            transitionalClampedVariationRatio,
            transitionalSmoothedAirVolume,
            selectedLongitudinalLevel,
            longitudinalBaseAirVolumeRaw,
            longitudinalBaseAirVolumeCapped,
            baseAirVolumeRaw,
            baseAirVolumeFinal,
            selectedTransitionalLevel,
            selectedTransitionalLevelMinAirVolume,
            selectedTransitionalLevelMaxAirVolume,
            selectedTransitionalLevelMidAirVolume,
            "VariableFan -> OpenDuration -> AlternateRunNum",
            ventilation.Strategy.AirVolumeChangeLimit.UpgradeDelayTime,
            ventilation.Strategy.AirVolumeChangeLimit.DownGradeDelayTime);
    }

    private static GasAnalysis BuildGasAnalysis(
        EnvironmentControlInput snapshot,
        ResolvedVentilationContext context,
        VentilationBusinessConfiguration ventilation,
        int dayAge,
        TimeSpan currentClockTime,
        string ventilationMode,
        double? baseAirVolume)
    {
        var co2GasRule = ventilation.GasRules.FirstOrDefault(rule => rule.GasKind == GasKind.CO2);
        var nh3GasRule = ventilation.GasRules.FirstOrDefault(rule => rule.GasKind == GasKind.NH3);

        var co2RuleDayAgeActive = VentilationCurveResolver.IsDayAgeInRange(dayAge, co2GasRule?.StartDayAge, co2GasRule?.StopDayAge);
        var co2RuleTimeActive = VentilationCurveResolver.IsTimeWindowActive(co2GasRule?.StartTime, co2GasRule?.StopTime, currentClockTime);
        var co2RuleActive = co2GasRule is not null && co2RuleDayAgeActive && co2RuleTimeActive;
        double? co2UpperLimit = context.CO2UpperLimit is null || co2GasRule is null
            ? null
            : context.CO2UpperLimit.Value + co2GasRule.UpperLimitDeviation;
        double? co2LowerLimit = context.CO2LowerLimit is null || co2GasRule?.LowerLimitDeviation is null
            ? null
            : context.CO2LowerLimit.Value + co2GasRule.LowerLimitDeviation.Value;
        var co2HighTriggered = co2RuleActive
            && snapshot.CO2SensorAvailable
            && snapshot.CO2 is not null
            && co2UpperLimit is not null
            && snapshot.CO2 > co2UpperLimit;
        var co2LowTriggered = co2RuleActive
            && ventilationMode != "LongitudinalVentilation"
            && snapshot.CO2SensorAvailable
            && snapshot.CO2 is not null
            && co2LowerLimit is not null
            && snapshot.CO2 < co2LowerLimit;
        var co2AdjustedAirVolume = ResolveGasAdjustedAirVolume(
            baseAirVolume,
            co2HighTriggered,
            co2GasRule?.ExceedUpperLimitAirVolumeAdd,
            co2LowTriggered,
            co2GasRule?.UnderUpperLimitAirVolumeReduce);

        var nh3RuleDayAgeActive = VentilationCurveResolver.IsDayAgeInRange(dayAge, nh3GasRule?.StartDayAge, nh3GasRule?.StopDayAge);
        var nh3RuleTimeActive = VentilationCurveResolver.IsTimeWindowActive(nh3GasRule?.StartTime, nh3GasRule?.StopTime, currentClockTime);
        var nh3RuleActive = nh3GasRule is not null && nh3RuleDayAgeActive && nh3RuleTimeActive;
        double? nh3UpperLimit = context.NH3UpperLimit is null || nh3GasRule is null
            ? null
            : context.NH3UpperLimit.Value + nh3GasRule.UpperLimitDeviation;
        var nh3HighTriggered = nh3RuleActive
            && snapshot.NH3SensorAvailable
            && snapshot.NH3 is not null
            && nh3UpperLimit is not null
            && snapshot.NH3 > nh3UpperLimit;
        var nh3AdjustedAirVolume = ResolveGasAdjustedAirVolume(
            baseAirVolume,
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

        return new GasAnalysis(
            co2RuleDayAgeActive,
            co2RuleTimeActive,
            co2UpperLimit,
            co2LowerLimit,
            co2HighTriggered,
            co2LowTriggered,
            co2AdjustedAirVolume,
            nh3RuleDayAgeActive,
            nh3RuleTimeActive,
            nh3UpperLimit,
            nh3HighTriggered,
            nh3AdjustedAirVolume,
            gasCorrectionTriggered,
            gasCorrectionReason,
            gasCorrectedAirVolume);
    }

    private static DehumidificationAnalysis BuildDehumidificationAnalysis(
        EnvironmentControlInput snapshot,
        VentilationBusinessConfiguration ventilation,
        int dayAge,
        TimeSpan currentClockTime,
        double? humidityDeviation,
        bool gasCorrectionTriggered,
        double? baseAirVolume)
    {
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
        var dehumidificationBlockedByWetCurtain = ventilation.Dehumidification.WHStopDisposeHumidity && snapshot.WetCurtainActive;
        var dehumidificationBlockedByHeating = ventilation.Dehumidification.UnderHeatStopDisposeHumidity && snapshot.HeatingActive;
        var dehumidificationTriggered =
            snapshot.AllowDehumidification
            && ventilation.Dehumidification.EnabledStatus
            && snapshot.HumiditySensorAvailable
            && dehumidificationDayAgeActive
            && dehumidificationTimeActive
            && dehumidificationHumidityTriggered
            && !dehumidificationBlockedByWetCurtain
            && !dehumidificationBlockedByHeating
            && !gasCorrectionTriggered;
        var dehumidifiedAirVolume = ResolveDehumidifiedAirVolume(
            baseAirVolume,
            dehumidificationTriggered,
            ventilation.Dehumidification.DisposeHumidityAirVolumeAdd);

        return new DehumidificationAnalysis(
            dehumidificationDayAgeActive,
            dehumidificationTimeActive,
            dehumidificationHumidityTriggered,
            dehumidificationBlockedByWetCurtain,
            dehumidificationBlockedByHeating,
            dehumidificationTriggered,
            dehumidifiedAirVolume);
    }

    private static LongitudinalExitAnalysis BuildLongitudinalExitAnalysis(
        EnvironmentControlInput snapshot,
        VentilationBusinessConfiguration ventilation,
        double? resolvedStartLongWindTemperature)
    {
        double? lowestLongitudinalStartTempDeviation = ventilation.LongitudinalLevels.Count == 0
            ? null
            : ventilation.LongitudinalLevels.Min(item => item.StartTempDeviation);
        double? longitudinalExitIndoorTempThreshold = resolvedStartLongWindTemperature is null || lowestLongitudinalStartTempDeviation is null
            ? null
            : resolvedStartLongWindTemperature.Value + lowestLongitudinalStartTempDeviation.Value + ventilation.Strategy.LongitudinalVentilation.ExitTempDeviation;
        var longitudinalExitIndoorTempCheck = snapshot.IndoorAvgTemp is not null
            && longitudinalExitIndoorTempThreshold is not null
            && snapshot.IndoorAvgTemp < longitudinalExitIndoorTempThreshold;

        return new LongitudinalExitAnalysis(
            lowestLongitudinalStartTempDeviation,
            longitudinalExitIndoorTempThreshold,
            longitudinalExitIndoorTempCheck);
    }

    private static NegativePressureAnalysis BuildPressureAnalysis(
        EnvironmentControlInput snapshot,
        VentilationBusinessConfiguration ventilation,
        string ventilationMode)
    {
        var transitionalTargetPressure = ResolveTransitionalTargetPressure(
            ventilation.NegativePressure.Transitional,
            snapshot.OutdoorTemp,
            snapshot.IndoorAvgTemp);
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
        var pressureDeviation = snapshot.Pressure is null || currentTargetPressure is null
            ? null
            : snapshot.Pressure - currentTargetPressure;
        var pressureNeedsOpenInlet = snapshot.Pressure is not null && pressureLowerBound is not null && snapshot.Pressure < pressureLowerBound;
        var pressureNeedsCloseInlet = snapshot.Pressure is not null && pressureUpperBound is not null && snapshot.Pressure > pressureUpperBound;

        return new NegativePressureAnalysis(
            transitionalTargetPressure,
            longitudinalTargetPressure,
            currentTargetPressure,
            pressureDeviation,
            pressureLowerBound,
            pressureUpperBound,
            pressureNeedsOpenInlet,
            pressureNeedsCloseInlet);
    }

    private static IReadOnlyList<ResolvedValueDescriptor> BuildResolvedValueDescriptors(
        EnvironmentControlInput snapshot,
        ComputationAnalysisSnapshot analysis) =>
    [
        .. BuildScenarioDescriptors(snapshot, analysis),
        .. BuildResolvedContextDescriptors(snapshot, analysis),
        .. BuildModeDescriptors(snapshot, analysis),
        .. BuildBaseAirVolumeDescriptors(analysis),
        .. BuildLevelDescriptors(analysis),
        .. BuildGasDescriptors(snapshot, analysis),
        .. BuildDehumidificationDescriptors(snapshot, analysis),
        .. BuildFinalDemandDescriptors(analysis),
        .. BuildNegativePressureDescriptors(analysis),
        .. BuildLongitudinalExitDescriptors(analysis)
    ];

    private static IReadOnlyList<ResolvedValueDescriptor> BuildScenarioDescriptors(
        EnvironmentControlInput snapshot,
        ComputationAnalysisSnapshot analysis) =>
    [
        CreateDescriptor("scenario.dayAge", "场景输入", "测试日龄", analysis.DayAge, "日", "Input.DayAge ?? BatchStartTime推导 ?? Breeding.DayAge", "EnvironmentControlInput + BreedingInformationConfig", nameof(Compute)),
        CreateDescriptor("scenario.currentQuantity", "场景输入", "测试存栏", analysis.CurrentQuantity, "只", "Input.CurrentQuantity ?? Breeding.CurrentQuantity", "EnvironmentControlInput + BreedingInformationConfig", nameof(Compute)),
        CreateDescriptor("scenario.outdoorTemperature", "场景输入", "室外温度", snapshot.OutdoorTemp, "°C", "Input.OutdoorTemp", "EnvironmentControlInput", nameof(Compute)),
        CreateDescriptor("scenario.indoorAverageTemperature", "场景输入", "舍内平均温度", snapshot.IndoorAvgTemp, "°C", "Input.IndoorAvgTemp", "EnvironmentControlInput", nameof(Compute)),
        CreateDescriptor("scenario.indoorHumidity", "场景输入", "舍内湿度", snapshot.Humidity, "%", "Input.Humidity", "EnvironmentControlInput", nameof(Compute)),
        CreateDescriptor("scenario.co2", "场景输入", "CO2", snapshot.CO2, "ppm", "Input.CO2", "EnvironmentControlInput", nameof(Compute)),
        CreateDescriptor("scenario.nh3", "场景输入", "NH3", snapshot.NH3, "ppm", "Input.NH3", "EnvironmentControlInput", nameof(Compute)),
        CreateDescriptor("scenario.pressure", "场景输入", "静压/负压", snapshot.Pressure, "Pa", "Input.Pressure", "EnvironmentControlInput", nameof(Compute)),
        CreateDescriptor("scenario.daytime", "场景输入", "是否白天", snapshot.IsDaytime, null, "Input.IsDaytime", "EnvironmentControlInput", nameof(Compute)),
        CreateDescriptor("scenario.heating", "场景输入", "加热状态", snapshot.HeatingActive, null, "Input.HeatingActive", "EnvironmentControlInput", nameof(Compute))
    ];

    private static IReadOnlyList<ResolvedValueDescriptor> BuildResolvedContextDescriptors(
        EnvironmentControlInput snapshot,
        ComputationAnalysisSnapshot analysis) =>
    [
        CreateDescriptor("matched.temperatureCurve", "曲线命中", "温度曲线解析结构", analysis.CurveMatch.ActiveTemperature, null, "默认按日龄线性插值；若无法插值则按最近日龄兜底", "DayAgeTemperatureCurve", nameof(SelectByDayAge)),
        CreateDescriptor("matched.weatherCurve", "曲线命中", "环境曲线解析结构", analysis.CurveMatch.ActiveWeather, null, "默认按日龄线性插值；若无法插值则按最近日龄兜底", "DayAgeWeatherCurve", nameof(SelectByDayAge)),
        CreateDescriptor("matched.ventilationCurve", "曲线命中", "通风曲线解析结构", analysis.CurveMatch.ActiveVentilation, null, "默认按日龄线性插值；若无法插值则按最近日龄兜底", "DayAgeVentilationCurve", nameof(SelectByDayAge)),
        CreateDescriptor("matched.respiratoryCurve", "曲线命中", "呼吸量日龄曲线解析结果", new
        {
            DayAge = analysis.CurveMatch.ActiveRespiratoryCurve?.DayAge,
            OutdoorTemp = snapshot.OutdoorTemp,
            TargetValue = analysis.CurveMatch.ActiveRespiratoryPoint?.TargetValue
        }, null, "呼吸量解析依赖日龄与室外温度；当前展示本次计算真正使用的日龄、室外温度与目标呼吸量", "DayAgeRespiratoryCapacityCurve + Scenario.OutdoorTemperature", nameof(ResolveRespiratoryPoint)),
        CreateDescriptor("matched.weightCurve", "曲线命中", "体重曲线解析结构", analysis.CurveMatch.ActiveWeight, null, "默认按日龄线性插值；若无法插值则按最近日龄兜底", "DayAgeWeightCurve", nameof(SelectByDayAge)),
        CreateDescriptor("intermediate.weight", "中间变量", "命中单只体重", analysis.ResolvedInput.Weight, "kg", "ActiveWeightCurve.Weight", "DayAgeWeightCurve", nameof(Compute)),
        CreateDescriptor("intermediate.totalLiveWeight", "中间变量", "总活体重量", analysis.ResolvedInput.TotalLiveWeight, "kg", "CurrentQuantity * Weight", "Scenario + DayAgeWeightCurve", nameof(Compute)),
        CreateDescriptor("intermediate.respiratoryTarget", "中间变量", "呼吸量目标值", analysis.ResolvedInput.RespiratoryTarget, "m3/h/kg", "使用 dayAge + outdoorTemperature 共同解析，取 ActiveRespiratoryPoint.TargetValue", "DayAgeRespiratoryCapacityCurve + List + Scenario.OutdoorTemperature", nameof(ResolveRespiratoryPoint)),
        CreateDescriptor("intermediate.humidityDeviation", "中间变量", "舍内湿度相对目标湿度偏差", analysis.ResolvedInput.HumidityDeviation, "%", "IndoorHumidity - TargetHumidity", "Scenario + DayAgeWeatherCurve", nameof(Compute), "正值表示当前湿度高于目标湿度，负值表示当前湿度低于目标湿度。"),
        CreateDescriptor("intermediate.temperatureToComfortDelta", "中间变量", "舍温相对舒适温度差", analysis.ResolvedInput.TemperatureToComfortDelta, "°C", "IndoorAverageTemperature - ResolvedComfortTemperature", "Scenario + DayAgeTemperatureCurve + VentilationQuantityRectification", nameof(Compute), "正值表示当前舍温高于舒适温度，负值表示当前舍温低于舒适温度。"),
        CreateDescriptor("intermediate.temperatureToLongitudinalDelta", "中间变量", "舍温相对纵向启动温差", analysis.ResolvedInput.TemperatureToLongitudinalDelta, "°C", "IndoorAverageTemperature - ResolvedStartLongWindTemperature", "Scenario + DayAgeTemperatureCurve + VentilationQuantityRectification", nameof(Compute), "正值表示当前舍温已高于纵向启动阈值，负值表示尚未达到纵向启动阈值。"),
        CreateDescriptor("intermediate.resolvedMinVentilationBase", "中间变量", "解析后最小通风基础值", analysis.ResolvedInput.ResolvedMinVentilationBase, "m3/h", "CurrentQuantity * Weight * (RespiratoryTarget + MiniRespiratoryCapacityRect) + MiniVentilationQuantityRect", "Scenario + DayAgeWeightCurve + DayAgeRespiratoryCapacityCurve + VentilationQuantityRectification", nameof(Compute)),
        CreateDescriptor("intermediate.resolvedMaxValueLimit", "中间变量", "当前日龄最大风量限制", analysis.ResolvedInput.ResolvedMaxValueLimit, "m3/h", "ActiveVentilationCurve.MaxValueLimit", "DayAgeVentilationCurve", nameof(Compute)),
        CreateDescriptor("intermediate.resolvedLongVentLevelLimit", "中间变量", "当前日龄纵向最高允许档位", analysis.ResolvedInput.ResolvedLongVentLevelLimit, "级", "ActiveVentilationCurve.LongVentLevelLimit", "DayAgeVentilationCurve", nameof(Compute), "这是通风曲线给出的纵向档位上限，不是温度值；运行态会用它限制可选纵向档位的最高级别。"),
        CreateDescriptor("resolved.comfortTemperature", "解析结果", "解析后舒适温度", analysis.ResolvedInput.ResolvedComfortTemperature, "°C", "TargetTemperature + ComfortTemperatureDeviation + ComfortTemperatureRect", "DayAgeTemperatureCurve + VentilationQuantityRectification", nameof(Compute), "这是用于模式判断的实际舒适温度阈值，等于目标温度加舒适温差，再叠加通风量修正。"),
        CreateDescriptor("resolved.startLongWindTemperature", "解析结果", "解析后纵向启动温度", analysis.ResolvedInput.ResolvedStartLongWindTemperature, "°C", "TargetTemperature + StartLongWindTemperatureDeviation + StartLongWindTempDeviationRect", "DayAgeTemperatureCurve + VentilationQuantityRectification", nameof(Compute), "这是用于模式判断的实际纵向启动温度阈值，等于目标温度加纵向启动温差，再叠加通风量修正。"),
        CreateDescriptor("resolved.tranVentMinValue", "解析结果", "修正后过渡最小风量", analysis.ResolvedInput.ResolvedTranVentMinValue, "m3/h", "TranVentMinValue + TranVentMinValueRect", "DayAgeVentilationCurve + VentilationQuantityRectification", nameof(Compute)),
        CreateDescriptor("resolved.tranVentMaxValue", "解析结果", "修正后过渡最大风量", analysis.ResolvedInput.ResolvedTranVentMaxValue, "m3/h", "TranVentMaxValue + TranVentMaxValueRect", "DayAgeVentilationCurve + VentilationQuantityRectification", nameof(Compute)),
        CreateDescriptor("resolved.co2UpperLimit", "解析结果", "解析后 CO2 上限", analysis.CurveMatch.ActiveWeather?.CO2UpperLimit, "ppm", "ActiveWeatherCurve.CO2UpperLimit", "DayAgeWeatherCurve", nameof(Compute)),
        CreateDescriptor("resolved.co2LowerLimit", "解析结果", "解析后 CO2 下限", analysis.CurveMatch.ActiveWeather?.CO2LowerLimit, "ppm", "ActiveWeatherCurve.CO2LowerLimit", "DayAgeWeatherCurve", nameof(Compute)),
        CreateDescriptor("resolved.nh3UpperLimit", "解析结果", "解析后 NH3 上限", analysis.CurveMatch.ActiveWeather?.NH3UpperLimit, "ppm", "ActiveWeatherCurve.NH3UpperLimit", "DayAgeWeatherCurve", nameof(Compute)),
        CreateDescriptor("resolved.targetHumidity", "解析结果", "解析后目标湿度", analysis.CurveMatch.ActiveWeather?.TargetHumidity, "%", "ActiveWeatherCurve.TargetHumidity", "DayAgeWeatherCurve", nameof(Compute))
    ];

    private static IReadOnlyList<ResolvedValueDescriptor> BuildModeDescriptors(
        EnvironmentControlInput snapshot,
        ComputationAnalysisSnapshot analysis) =>
    [
        CreateDescriptor("decision.co2Exceeded", "决策判断", "是否超过天气曲线 CO2 上限", analysis.DecisionChecks.Co2Exceeded, null, "CO2 > ResolvedCO2UpperLimit", "Scenario + DayAgeWeatherCurve", nameof(Compute)),
        CreateDescriptor("decision.nh3Exceeded", "决策判断", "是否超过天气曲线 NH3 上限", analysis.DecisionChecks.Nh3Exceeded, null, "NH3 > ResolvedNH3UpperLimit", "Scenario + DayAgeWeatherCurve", nameof(Compute)),
        CreateDescriptor("decision.shouldDehumidify", "决策判断", "是否达到除湿湿度门槛", analysis.DecisionChecks.ShouldDehumidify, null, "AllowDehumidification && HumiditySensorAvailable && EnabledStatus && HumidityDeviation >= StartDisposeHumidityDeviation", "Scenario + DehumidificationConfig + DayAgeWeatherCurve", nameof(Compute)),
        CreateDescriptor("decision.longitudinalCandidate", "决策判断", "是否满足纵向通风候选", analysis.Mode.LongitudinalCandidate, null, "AllowLongitudinalVentilation && WindSpeedCheck && OutdoorTempCheck && IndoorLowTempCheck && FirstLevelTempCheck", "Scenario + TemperatureCurve + Strategy + LongitudinalLevelConfig", nameof(Compute)),
        CreateDescriptor("decision.wetCurtainActive", "决策判断", "湿帘当前状态", snapshot.WetCurtainActive, null, "Input.WetCurtainActive", "EnvironmentControlInput", nameof(Compute)),
        CreateDescriptor("mode.longitudinal.windSpeedCheck", "模式选择", "纵向风速条件", analysis.Mode.LongitudinalWindSpeedCheck, null, "WindSpeed > MinWindSpeedLimit", "Scenario.WindSpeed + VentilationStrategyConfig", nameof(Compute)),
        CreateDescriptor("mode.longitudinal.outdoorTempThreshold", "模式选择", "纵向室外温度阈值", analysis.Mode.LongitudinalOutdoorTempThreshold, "°C", "ResolvedStartLongWindTemperature + OutLowTempLimitDeviation", "DayAgeTemperatureCurve + VentilationQuantityRectification + VentilationStrategyConfig", nameof(Compute)),
        CreateDescriptor("mode.longitudinal.outdoorTempCheck", "模式选择", "纵向室外温度条件", analysis.Mode.LongitudinalOutdoorTempCheck, null, "OutdoorTemperature > ResolvedStartLongWindTemperature + OutLowTempLimitDeviation", "Scenario + resolved start-long threshold + strategy", nameof(Compute)),
        CreateDescriptor("mode.longitudinal.lowIndoorTempThreshold", "模式选择", "纵向舍温下限阈值", analysis.Mode.LongitudinalIndoorLowLimitThreshold, "°C", "LongitudinalVentilation.LowIndoorAvgTemp", "VentilationStrategyConfig", nameof(Compute)),
        CreateDescriptor("mode.longitudinal.lowIndoorTempCheck", "模式选择", "纵向舍温下限条件", analysis.Mode.LongitudinalIndoorLowLimitCheck, null, "IndoorAverageTemperature > LowIndoorAvgTemp", "Scenario + VentilationStrategyConfig", nameof(Compute)),
        CreateDescriptor("mode.longitudinal.indoorTempThreshold", "模式选择", "纵向首档室内温度阈值", analysis.Mode.LongitudinalIndoorTempThreshold, "°C", "ResolvedStartLongWindTemperature + FirstLongitudinalLevel.StartTempDeviation", "DayAgeTemperatureCurve + VentilationQuantityRectification + LongitudinalVentilationConfig", nameof(Compute)),
        CreateDescriptor("mode.longitudinal.indoorTempCheck", "模式选择", "纵向首档室内温度条件", analysis.Mode.LongitudinalIndoorTempCheck, null, "IndoorAverageTemperature > ResolvedStartLongWindTemperature + FirstLongitudinalLevel.StartTempDeviation", "Scenario + resolved start-long threshold + first longitudinal level", nameof(Compute)),
        CreateDescriptor("mode.current", "模式选择", "当前通风模式", analysis.Mode.VentilationMode, null, analysis.Mode.VentilationModeReason, "Input + resolved curves + unified control service", nameof(Compute))
    ];

    private static IReadOnlyList<ResolvedValueDescriptor> BuildBaseAirVolumeDescriptors(
        ComputationAnalysisSnapshot analysis) =>
    [
        CreateDescriptor("base.minVent.raw", "基础风量", "基础最小风量原值", analysis.ResolvedInput.MinVentBaseRaw, "m3/h", "CurrentQuantity * Weight * RespiratoryTarget", "Scenario + DayAgeWeightCurve + DayAgeRespiratoryCapacityCurve", nameof(Compute)),
        CreateDescriptor("base.minVent.afterRespiratoryRect", "基础风量", "最小风量呼吸量修正后", analysis.ResolvedInput.MinVentBaseAfterRespiratoryRect, "m3/h", "CurrentQuantity * Weight * (RespiratoryTarget + MiniRespiratoryCapacityRect)", "Scenario + DayAgeWeightCurve + DayAgeRespiratoryCapacityCurve + VentilationQuantityRectification", nameof(Compute)),
        CreateDescriptor("base.minVent.afterQuantityRect", "基础风量", "最小风量通风量修正后", analysis.ResolvedInput.MinVentBaseAfterQuantityRect, "m3/h", "MinimumVentilationBaseAfterRespiratoryRect + MiniVentilationQuantityRect", "resolved min ventilation base + VentilationQuantityRectification", nameof(Compute)),
        CreateDescriptor("base.minVent.hasPreviousFinalDemand", "基础风量", "是否存在上一周期最终风量", analysis.BaseAirVolume.MiniVentHasPreviousFinalDemand, null, "Compute(configuration, scenario) 未接收历史 state", "current analysis input", nameof(Compute), "该方法没有上一拍状态输入，因此这里恒为 false。"),
        CreateDescriptor("base.minVent.variationRatio", "基础风量", "最小通风变化量比例", analysis.BaseAirVolume.MiniVentVariationRatio, null, "requires PreviousFinalDemandAirVolume + PreviousIndoorAverageTemperature", "current state + current snapshot + ventilation strategy", nameof(Compute), "真实运行态的最小通风变化比例依赖上一拍风量与上一拍舍温；当前 Compute 只有 scenario，没有历史 state，因此该值无法准确求得。"),
        CreateDescriptor("base.transitional.raw", "基础风量", "过渡通风基础风量", analysis.BaseAirVolume.TransitionalBaseAirVolumeRaw, "m3/h", "TranVentMinValue + (TranVentMaxValue - TranVentMinValue) * (IndoorAvgTemp - ComfortTemperature) / (StartLongWindTemperature - ComfortTemperature)", "Scenario + DayAgeVentilationCurve + DayAgeTemperatureCurve", nameof(ResolveTransitionalBaseAirVolume)),
        CreateDescriptor("base.transitional.capped", "基础风量", "过渡通风限幅后风量", analysis.BaseAirVolume.TransitionalBaseAirVolumeCapped, "m3/h", "Min(TransitionalBaseAirVolume, MaxValueLimit)", "transitional base air volume + DayAgeVentilationCurve", nameof(CapAirVolume)),
        CreateDescriptor("base.transitional.hasPreviousFinalDemand", "过渡平滑", "是否存在上一周期最终风量", analysis.BaseAirVolume.TransitionalHasPreviousFinalDemand, null, "runtime previous final demand availability", "current visualization runtime", nameof(Compute), "当前运行时未接入上一周期最终风量，因此平滑链路会退化为直接使用当前目标风量。"),
        CreateDescriptor("base.transitional.requestedVariationRatio", "过渡平滑", "请求变化比例", analysis.BaseAirVolume.TransitionalRequestedVariationRatio, null, "Abs(TargetBaseAirVolume - PreviousFinalDemand) / PreviousFinalDemand", "transitional target + previous final demand", nameof(ResolveRequestedVariationRatio)),
        CreateDescriptor("base.transitional.clampedVariationRatio", "过渡平滑", "限幅后变化比例", analysis.BaseAirVolume.TransitionalClampedVariationRatio, null, "Clamp(RequestedVariationRatio, MinVariation, MaxVariation)", "transitional strategy + requested variation ratio", nameof(ResolveSmoothedAirVolume)),
        CreateDescriptor("base.transitional.smoothedAirVolume", "过渡平滑", "平滑后基础风量", analysis.BaseAirVolume.TransitionalSmoothedAirVolume, "m3/h", "if no PreviousFinalDemand then TransitionalBaseAirVolume else PreviousFinalDemand * (1 +/- ClampedVariationRatio)", "transitional strategy + previous final demand + target air volume", nameof(ResolveSmoothedAirVolume)),
        CreateDescriptor("base.longitudinal.raw", "基础风量", "纵向通风基础风量", analysis.BaseAirVolume.LongitudinalBaseAirVolumeRaw, "m3/h", "SelectedLongitudinalLevel.LevelAirVolume", "LongitudinalVentilationConfig", nameof(VentilationLevelResolver.ResolveLongitudinalLevelByTemperature)),
        CreateDescriptor("base.longitudinal.capped", "基础风量", "纵向通风限幅后风量", analysis.BaseAirVolume.LongitudinalBaseAirVolumeCapped, "m3/h", "Min(LongitudinalBaseAirVolume, MaxValueLimit)", "longitudinal level + DayAgeVentilationCurve", nameof(CapAirVolume)),
        CreateDescriptor("base.current.raw", "基础风量", "当前模式基础风量", analysis.BaseAirVolume.BaseAirVolumeRaw, "m3/h", "switch(mode) => mini/transitional/longitudinal", "mode selection + resolved curves + levels", nameof(Compute)),
        CreateDescriptor("base.current.final", "基础风量", "当前模式最终基础风量", analysis.BaseAirVolume.BaseAirVolumeFinal, "m3/h", "mode-specific capped/floor result", "mode selection + resolved curves + levels", nameof(Compute))
    ];

    private static IReadOnlyList<ResolvedValueDescriptor> BuildLevelDescriptors(
        ComputationAnalysisSnapshot analysis) =>
    [
        CreateDescriptor("level.transitional.selectedName", "档位选择", "过渡档位名称", analysis.BaseAirVolume.SelectedTransitionalLevel?.LevelName, null, "select first matching air-volume range, fallback nearest midpoint", "TransitionalVentilationLevelConfig", nameof(VentilationLevelResolver.ResolveTransitionalLevel)),
        CreateDescriptor("level.transitional.selectedSort", "档位选择", "过渡档位序号", analysis.BaseAirVolume.SelectedTransitionalLevel?.Sort, null, "SelectedTransitionalLevel.Sort", "TransitionalVentilationLevelConfig", nameof(VentilationLevelResolver.ResolveTransitionalLevel)),
        CreateDescriptor("level.transitional.selectedMinAirVolume", "档位选择", "过渡档位最小风量", analysis.BaseAirVolume.SelectedTransitionalLevelMinAirVolume, "m3/h", "Min(SelectedTransitionalLevel.AirVolume)", "TransitionalVentilationLevelConfig", nameof(VentilationLevelResolver.ResolveTransitionalLevel)),
        CreateDescriptor("level.transitional.selectedMaxAirVolume", "档位选择", "过渡档位最大风量", analysis.BaseAirVolume.SelectedTransitionalLevelMaxAirVolume, "m3/h", "Max(SelectedTransitionalLevel.AirVolume)", "TransitionalVentilationLevelConfig", nameof(VentilationLevelResolver.ResolveTransitionalLevel)),
        CreateDescriptor("level.transitional.selectedMidAirVolume", "档位选择", "过渡档位中值风量", analysis.BaseAirVolume.SelectedTransitionalLevelMidAirVolume, "m3/h", "(MinAirVolume + MaxAirVolume) / 2", "TransitionalVentilationLevelConfig", nameof(CalculateTransitionalLevelMidpoint)),
        CreateDescriptor("level.transitional.controlPriority", "档位选择", "同档位调风优先级", analysis.BaseAirVolume.AirVolumeControlPriority, null, "VariableFan -> OpenDuration -> AlternateRunNum", "process document 1.3.5.4", nameof(Compute)),
        CreateDescriptor("level.transitional.upgradeDelaySeconds", "档位选择", "升档延时", analysis.BaseAirVolume.UpgradeDelaySeconds, "s", "AirVolumeChangeLimit.UpgradeDelayTime", "VentilationStrategyConfig", nameof(Compute)),
        CreateDescriptor("level.transitional.downgradeDelaySeconds", "档位选择", "降档延时", analysis.BaseAirVolume.DowngradeDelaySeconds, "s", "AirVolumeChangeLimit.DownGradeDelayTime", "VentilationStrategyConfig", nameof(Compute)),
        CreateDescriptor("level.longitudinal.selectedName", "档位选择", "纵向档位名称", analysis.BaseAirVolume.SelectedLongitudinalLevel?.LevelName, null, "select highest level where IndoorAvgTemp >= ResolvedStartLongWindTemperature + StartTempDeviation and LevelIndex <= LongVentLevelLimit", "LongitudinalVentilationConfig + DayAgeVentilationCurve + DayAgeTemperatureCurve", nameof(VentilationLevelResolver.ResolveLongitudinalLevelByTemperature)),
        CreateDescriptor("level.longitudinal.selectedAirVolume", "档位选择", "纵向档位风量", analysis.BaseAirVolume.SelectedLongitudinalLevel?.LevelAirVolume, "m3/h", "SelectedLongitudinalLevel.LevelAirVolume", "LongitudinalVentilationConfig", nameof(ResolveLongitudinalLevel)),
        CreateDescriptor("level.longitudinal.selectedStartTempDeviation", "档位选择", "纵向档位启动温差", analysis.BaseAirVolume.SelectedLongitudinalLevel?.StartTempDeviation, "°C", "SelectedLongitudinalLevel.StartTempDeviation", "LongitudinalVentilationConfig", nameof(ResolveLongitudinalLevel))
    ];

    private static IReadOnlyList<ResolvedValueDescriptor> BuildGasDescriptors(
        EnvironmentControlInput snapshot,
        ComputationAnalysisSnapshot analysis) =>
    [
        CreateDescriptor("gas.co2.ruleDayAgeActive", "GasCorrection", "CO2 rule day-age active", analysis.Gas.Co2RuleDayAgeActive, null, "StartDayAge <= DayAge <= StopDayAge", "GasRuleConfiguration + current day-age", nameof(IsDayAgeInRange)),
        CreateDescriptor("gas.co2.ruleTimeActive", "GasCorrection", "CO2 rule time active", analysis.Gas.Co2RuleTimeActive, null, "StartTime <= snapshot.Timestamp.TimeOfDay <= StopTime", "GasRuleConfiguration + snapshot timestamp", nameof(IsTimeWindowActive)),
        CreateDescriptor("gas.co2.upperLimit", "GasCorrection", "CO2 upper limit", analysis.Gas.Co2UpperLimit, "ppm", "ResolvedCO2UpperLimit + UpperLimitDeviation", "DayAgeWeatherCurve + GasRuleConfiguration", nameof(Compute)),
        CreateDescriptor("gas.co2.lowerLimit", "GasCorrection", "CO2 lower limit", analysis.Gas.Co2LowerLimit, "ppm", "ResolvedCO2LowerLimit + LowerLimitDeviation", "DayAgeWeatherCurve + GasRuleConfiguration", nameof(Compute)),
        CreateDescriptor("gas.co2.highTriggered", "GasCorrection", "CO2 high triggered", analysis.Gas.Co2HighTriggered, null, "CO2 > CO2UpperLimit", "Scenario + gas rule + weather curve", nameof(Compute)),
        CreateDescriptor("gas.co2.lowTriggered", "GasCorrection", "CO2 low triggered", analysis.Gas.Co2LowTriggered, null, "CO2 < CO2LowerLimit && mode != LongitudinalVentilation", "Scenario + gas rule + weather curve + mode", nameof(Compute)),
        CreateDescriptor("gas.co2.correctedAirVolume", "GasCorrection", "CO2 corrected air volume", analysis.Gas.Co2AdjustedAirVolume, "m3/h", "base air volume * (1 +/- ratio)", "base air volume + CO2 gas rule", nameof(ResolveGasAdjustedAirVolume)),
        CreateDescriptor("gas.nh3.ruleDayAgeActive", "GasCorrection", "NH3 rule day-age active", analysis.Gas.Nh3RuleDayAgeActive, null, "StartDayAge <= DayAge <= StopDayAge", "GasRuleConfiguration + current day-age", nameof(IsDayAgeInRange)),
        CreateDescriptor("gas.nh3.ruleTimeActive", "GasCorrection", "NH3 rule time active", analysis.Gas.Nh3RuleTimeActive, null, "StartTime <= snapshot.Timestamp.TimeOfDay <= StopTime", "GasRuleConfiguration + snapshot timestamp", nameof(IsTimeWindowActive)),
        CreateDescriptor("gas.nh3.upperLimit", "GasCorrection", "NH3 upper limit", analysis.Gas.Nh3UpperLimit, "ppm", "ResolvedNH3UpperLimit + UpperLimitDeviation", "DayAgeWeatherCurve + GasRuleConfiguration", nameof(Compute)),
        CreateDescriptor("gas.nh3.highTriggered", "GasCorrection", "NH3 high triggered", analysis.Gas.Nh3HighTriggered, null, "NH3 > NH3UpperLimit", "Scenario + gas rule + weather curve", nameof(Compute)),
        CreateDescriptor("gas.nh3.correctedAirVolume", "GasCorrection", "NH3 corrected air volume", analysis.Gas.Nh3AdjustedAirVolume, "m3/h", "base air volume * (1 + ratio)", "base air volume + NH3 gas rule", nameof(ResolveGasAdjustedAirVolume)),
        CreateDescriptor("gas.current.triggered", "GasCorrection", "Gas correction triggered", analysis.Gas.GasCorrectionTriggered, null, "CO2High || CO2Low || NH3High", "gas correction chain", nameof(Compute)),
        CreateDescriptor("gas.current.reason", "GasCorrection", "Gas correction reason", analysis.Gas.GasCorrectionReason, null, "CO2High / CO2Low / NH3High / None", "gas correction chain", nameof(Compute)),
        CreateDescriptor("gas.current.correctedAirVolume", "GasCorrection", "Gas corrected air volume", analysis.Gas.GasCorrectedAirVolume, "m3/h", "selected gas-corrected air volume", "gas correction chain", nameof(ResolveFinalDemandAirVolume))
    ];

    private static IReadOnlyList<ResolvedValueDescriptor> BuildDehumidificationDescriptors(
        EnvironmentControlInput snapshot,
        ComputationAnalysisSnapshot analysis) =>
    [
        CreateDescriptor("dehumidification.dayAgeActive", "Dehumidification", "Dehumidification day-age active", analysis.Dehumidification.DehumidificationDayAgeActive, null, "StartDayAge <= DayAge <= StopDayAge", "DehumidificationConfig + current day-age", nameof(IsDayAgeInRange)),
        CreateDescriptor("dehumidification.timeActive", "Dehumidification", "Dehumidification time active", analysis.Dehumidification.DehumidificationTimeActive, null, "StartTime <= snapshot.Timestamp.TimeOfDay <= StopTime", "DehumidificationConfig + snapshot timestamp", nameof(IsTimeWindowActive)),
        CreateDescriptor("dehumidification.humidityTriggered", "Dehumidification", "Humidity threshold triggered", analysis.Dehumidification.DehumidificationHumidityTriggered, null, "HumidityDeviation >= StartDisposeHumidityDeviation", "Scenario + weather curve + dehumidification config", nameof(Compute)),
        CreateDescriptor("dehumidification.blockedByWetCurtain", "Dehumidification", "Blocked by wet curtain", analysis.Dehumidification.DehumidificationBlockedByWetCurtain, null, "WHStopDisposeHumidity && WetCurtainActive", "Scenario + DehumidificationConfig", nameof(Compute)),
        CreateDescriptor("dehumidification.blockedByHeating", "Dehumidification", "Blocked by heating", analysis.Dehumidification.DehumidificationBlockedByHeating, null, "UnderHeatStopDisposeHumidity && HeatingActive", "Scenario + DehumidificationConfig", nameof(Compute)),
        CreateDescriptor("dehumidification.triggered", "Dehumidification", "Dehumidification triggered", analysis.Dehumidification.DehumidificationTriggered, null, "Enabled && age/time/humidity valid && !blocked && !gasCorrection", "dehumidification chain", nameof(Compute)),
        CreateDescriptor("dehumidification.correctedAirVolume", "Dehumidification", "Dehumidified air volume", analysis.Dehumidification.DehumidifiedAirVolume, "m3/h", "base air volume * (1 + DisposeHumidityAirVolumeAdd)", "base air volume + dehumidification config", nameof(ResolveDehumidifiedAirVolume))
    ];

    private static IReadOnlyList<ResolvedValueDescriptor> BuildFinalDemandDescriptors(
        ComputationAnalysisSnapshot analysis) =>
    [
        CreateDescriptor("finalDemand.airVolume", "FinalDemand", "Final demand air volume", analysis.FinalDemandAirVolume, "m3/h", "gas corrected > dehumidified > base air volume", "base air volume + gas correction + dehumidification", nameof(ResolveFinalDemandAirVolume))
    ];

    private static IReadOnlyList<ResolvedValueDescriptor> BuildNegativePressureDescriptors(
        ComputationAnalysisSnapshot analysis) =>
    [
        CreateDescriptor("negativePressure.transitional.target", "NegativePressure", "Transitional target pressure", analysis.NegativePressure.TransitionalTargetPressure, "Pa", "interpolate by outdoor temp or indoor-outdoor temp delta", "NegativePressure.Transitional + scenario temperatures", nameof(ResolveTransitionalTargetPressure)),
        CreateDescriptor("negativePressure.longitudinal.target", "NegativePressure", "Longitudinal target pressure", analysis.NegativePressure.LongitudinalTargetPressure, "Pa", "Longitudinal.TargetPressure", "NegativePressure.Longitudinal", nameof(Compute)),
        CreateDescriptor("negativePressure.current.target", "NegativePressure", "Current target pressure", analysis.NegativePressure.CurrentTargetPressure, "Pa", "switch(mode) => transitional or longitudinal target pressure", "mode + negative pressure config", nameof(ResolveCurrentTargetPressure)),
        CreateDescriptor("negativePressure.current.deviation", "NegativePressure", "Current pressure deviation", analysis.NegativePressure.PressureDeviation, "Pa", "Scenario.Pressure - TargetPressure", "Scenario + resolved pressure target", nameof(Compute)),
        CreateDescriptor("negativePressure.current.lowerBound", "NegativePressure", "Pressure lower bound", analysis.NegativePressure.PressureLowerBound, "Pa", "TargetPressure - PressureHysteresis", "NegativePressureConfig", nameof(Compute)),
        CreateDescriptor("negativePressure.current.upperBound", "NegativePressure", "Pressure upper bound", analysis.NegativePressure.PressureUpperBound, "Pa", "TargetPressure + PressureHysteresis", "NegativePressureConfig", nameof(Compute)),
        CreateDescriptor("negativePressure.current.needOpenInlet", "NegativePressure", "Need open inlet", analysis.NegativePressure.PressureNeedsOpenInlet, null, "Pressure < LowerBound", "Scenario pressure + resolved pressure bounds", nameof(Compute)),
        CreateDescriptor("negativePressure.current.needCloseInlet", "NegativePressure", "Need close inlet", analysis.NegativePressure.PressureNeedsCloseInlet, null, "Pressure > UpperBound", "Scenario pressure + resolved pressure bounds", nameof(Compute))
    ];

    private static IReadOnlyList<ResolvedValueDescriptor> BuildLongitudinalExitDescriptors(
        ComputationAnalysisSnapshot analysis) =>
    [
        CreateDescriptor("mode.longitudinal.lowestStartTempDeviation", "ModeSelection", "纵向最低启动温差", analysis.LongitudinalExit.LowestLongitudinalStartTempDeviation, "°C", "Min(LongitudinalLevel.StartTempDeviation)", "LongitudinalVentilationConfig", nameof(Compute)),
        CreateDescriptor("mode.longitudinal.exitIndoorTempThreshold", "ModeSelection", "纵向退出温度阈值", analysis.LongitudinalExit.LongitudinalExitIndoorTempThreshold, "°C", "ResolvedStartLongWindTemperature + Min(StartTempDeviation) + ExitTempDeviation", "DayAgeTemperatureCurve + longitudinal levels + strategy", nameof(Compute)),
        CreateDescriptor("mode.longitudinal.exitIndoorTempCheck", "ModeSelection", "纵向退出条件", analysis.LongitudinalExit.LongitudinalExitIndoorTempCheck, null, "IndoorAverageTemperature < exit threshold", "Scenario + resolved exit threshold", nameof(Compute), "真实运行态只有在当前模式已经处于纵向时才会使用该退出条件；这里展示的是该阈值本身及其静态判断结果。")
    ];

    private ControlTruth BuildControlTruth(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput input)
    {
        var options = new EnvironmentControlPlannerOptions
        {
            CurveSelectionMode = DayAgeSelectionMode.LinearInterpolation
        };
        var planningResult = _controlService.Plan(
            configuration,
            input,
            VentilationControlState.Empty,
            currentPlan: null,
            options);

        return new ControlTruth(
            options,
            planningResult.Context,
            planningResult.Decision,
            planningResult.Decision.TriggeredRules);
    }

    private static ResolvedVentilationProfile BuildVentilationProfile(
        ComputationAnalysisSnapshot analysis) =>
        new()
        {
            CurrentDayAge = analysis.DayAge,
            CurrentQuantity = analysis.CurrentQuantity,
            ActiveTemperatureCurve = analysis.CurveMatch.ActiveTemperature,
            ActiveWeatherCurve = analysis.CurveMatch.ActiveWeather,
            ActiveVentilationCurve = analysis.CurveMatch.ActiveVentilation,
            ActiveRespiratoryCurve = analysis.CurveMatch.ActiveRespiratoryCurve,
            ActiveWeightCurve = analysis.CurveMatch.ActiveWeight,
            ResolvedComfortTemperature = analysis.ResolvedInput.ResolvedComfortTemperature,
            ResolvedStartLongWindTemperature = analysis.ResolvedInput.ResolvedStartLongWindTemperature,
            ResolvedTranVentMinValue = analysis.ResolvedInput.ResolvedTranVentMinValue,
            ResolvedTranVentMaxValue = analysis.ResolvedInput.ResolvedTranVentMaxValue,
            ResolvedMinVentilationBase = analysis.ResolvedInput.ResolvedMinVentilationBase,
            ResolvedCO2UpperLimit = analysis.Truth.Context.CO2UpperLimit,
            ResolvedCO2LowerLimit = analysis.Truth.Context.CO2LowerLimit,
            ResolvedNH3UpperLimit = analysis.Truth.Context.NH3UpperLimit,
            ResolvedTargetHumidity = analysis.Truth.Context.TargetHumidity
        };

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
            ComfortTemperatureDeviation = InterpolateDouble(lower.ComfortTemperatureDeviation, upper.ComfortTemperatureDeviation, ratio),
            LowAlarmTemperatureDeviation = InterpolateDouble(lower.LowAlarmTemperatureDeviation, upper.LowAlarmTemperatureDeviation, ratio),
            UpperAlarmTemperatureDeviation = InterpolateDouble(lower.UpperAlarmTemperatureDeviation, upper.UpperAlarmTemperatureDeviation, ratio),
            LongUpperAlarmTemperatureDeviation = InterpolateDouble(lower.LongUpperAlarmTemperatureDeviation, upper.LongUpperAlarmTemperatureDeviation, ratio),
            StartHeatingTemperatureDeviation = InterpolateDouble(lower.StartHeatingTemperatureDeviation, upper.StartHeatingTemperatureDeviation, ratio),
            StartLongWindTemperatureDeviation = InterpolateDouble(lower.StartLongWindTemperatureDeviation, upper.StartLongWindTemperatureDeviation, ratio),
            StartRefrigerationTemperatureDeviation = InterpolateDouble(lower.StartRefrigerationTemperatureDeviation, upper.StartRefrigerationTemperatureDeviation, ratio)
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
        double? startLongWindTemperature)
    {
        if (tranVentMinValue is null || tranVentMaxValue is null || indoorAverageTemperature is null || comfortTemperature is null || startLongWindTemperature is null)
        {
            return null;
        }

        var denominator = startLongWindTemperature.Value - comfortTemperature.Value;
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

    private sealed record ComputationAnalysisSnapshot(
        ControlTruth Truth,
        int DayAge,
        int CurrentQuantity,
        CurveMatchAnalysis CurveMatch,
        ResolvedInputAnalysis ResolvedInput,
        DecisionCheckAnalysis DecisionChecks,
        ModeAnalysis Mode,
        BaseAirVolumeAnalysis BaseAirVolume,
        GasAnalysis Gas,
        DehumidificationAnalysis Dehumidification,
        double? FinalDemandAirVolume,
        LongitudinalExitAnalysis LongitudinalExit,
        NegativePressureAnalysis NegativePressure);

    private sealed record CurveMatchAnalysis(
        DayAgeTemperatureCurveEntry? ActiveTemperature,
        DayAgeWeatherCurveEntry? ActiveWeather,
        DayAgeVentilationCurveEntry? ActiveVentilation,
        DayAgeRespiratoryCurveEntry? ActiveRespiratoryCurve,
        DayAgeWeightCurveEntry? ActiveWeight,
        OutdoorRespiratoryPoint? ActiveRespiratoryPoint);

    private sealed record ResolvedInputAnalysis(
        double? Weight,
        double? RespiratoryTarget,
        double? TotalLiveWeight,
        double? MinVentBaseRaw,
        double? MinVentBaseAfterRespiratoryRect,
        double? MinVentBaseAfterQuantityRect,
        double? ResolvedMinVentilationBase,
        double? ResolvedComfortTemperature,
        double? ResolvedStartLongWindTemperature,
        int? ResolvedTranVentMinValue,
        int? ResolvedTranVentMaxValue,
        int? ResolvedMaxValueLimit,
        int? ResolvedLongVentLevelLimit,
        double? HumidityDeviation,
        double? TemperatureToComfortDelta,
        double? TemperatureToLongitudinalDelta);

    private sealed record DecisionCheckAnalysis(
        bool ShouldDehumidify,
        bool Co2Exceeded,
        bool Nh3Exceeded);

    private sealed record ModeAnalysis(
        LongitudinalVentilationLevelConfiguration? FirstLongitudinalLevel,
        bool LongitudinalWindSpeedCheck,
        double? LongitudinalOutdoorTempThreshold,
        bool LongitudinalOutdoorTempCheck,
        double LongitudinalIndoorLowLimitThreshold,
        bool LongitudinalIndoorLowLimitCheck,
        double? LongitudinalIndoorTempThreshold,
        bool LongitudinalIndoorTempCheck,
        bool LongitudinalCandidate,
        string VentilationMode,
        string VentilationModeReason);

    private sealed record BaseAirVolumeAnalysis(
        double? MiniVentVariationRatio,
        bool MiniVentHasPreviousFinalDemand,
        double? TransitionalBaseAirVolumeRaw,
        double? TransitionalBaseAirVolumeCapped,
        bool TransitionalHasPreviousFinalDemand,
        double? TransitionalRequestedVariationRatio,
        double? TransitionalClampedVariationRatio,
        double? TransitionalSmoothedAirVolume,
        LongitudinalVentilationLevelConfiguration? SelectedLongitudinalLevel,
        double? LongitudinalBaseAirVolumeRaw,
        double? LongitudinalBaseAirVolumeCapped,
        double? BaseAirVolumeRaw,
        double? BaseAirVolumeFinal,
        TransitionalVentilationLevelConfiguration? SelectedTransitionalLevel,
        int? SelectedTransitionalLevelMinAirVolume,
        int? SelectedTransitionalLevelMaxAirVolume,
        double? SelectedTransitionalLevelMidAirVolume,
        string AirVolumeControlPriority,
        int UpgradeDelaySeconds,
        int DowngradeDelaySeconds);

    private sealed record GasAnalysis(
        bool Co2RuleDayAgeActive,
        bool Co2RuleTimeActive,
        double? Co2UpperLimit,
        double? Co2LowerLimit,
        bool Co2HighTriggered,
        bool Co2LowTriggered,
        double? Co2AdjustedAirVolume,
        bool Nh3RuleDayAgeActive,
        bool Nh3RuleTimeActive,
        double? Nh3UpperLimit,
        bool Nh3HighTriggered,
        double? Nh3AdjustedAirVolume,
        bool GasCorrectionTriggered,
        string GasCorrectionReason,
        double? GasCorrectedAirVolume);

    private sealed record DehumidificationAnalysis(
        bool DehumidificationDayAgeActive,
        bool DehumidificationTimeActive,
        bool DehumidificationHumidityTriggered,
        bool DehumidificationBlockedByWetCurtain,
        bool DehumidificationBlockedByHeating,
        bool DehumidificationTriggered,
        double? DehumidifiedAirVolume);

    private sealed record LongitudinalExitAnalysis(
        double? LowestLongitudinalStartTempDeviation,
        double? LongitudinalExitIndoorTempThreshold,
        bool LongitudinalExitIndoorTempCheck);

    private sealed record NegativePressureAnalysis(
        double? TransitionalTargetPressure,
        double? LongitudinalTargetPressure,
        double? CurrentTargetPressure,
        double? PressureDeviation,
        double? PressureLowerBound,
        double? PressureUpperBound,
        bool PressureNeedsOpenInlet,
        bool PressureNeedsCloseInlet);

    private sealed record ControlTruth(
        EnvironmentControlPlannerOptions Options,
        ResolvedVentilationContext Context,
        VentilationDecision Decision,
        IReadOnlyList<string> TriggeredRules);
}
