using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Decisions.Shared;

namespace Awing.EnvironmentControl.Domain.Runtime.Context;

/// <summary>
/// 负责把配置曲线、日龄、存栏和当前环境快照解析成一份本拍可复用的 Context。
/// 决策层应尽量消费 ResolvedVentilationContext，而不是重复回查原始配置。
/// </summary>
public sealed class ContextResolver
{
    /// <summary>
    /// 解析当前拍的业务上下文、阈值和曲线命中结果。
    /// </summary>
    public ResolvedVentilationContext Resolve(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        EnvironmentControlPlannerOptions? options = null)
    {
        options ??= new EnvironmentControlPlannerOptions();

        var dayAge = snapshot.EffectiveDayAge(configuration);
        var currentQuantity = snapshot.EffectiveCurrentQuantity(configuration);
        var ventilation = configuration.Ventilation;
        var rectification = ventilation.Rectification;

        var temperatureCurve = VentilationCurveResolver.ResolveTemperatureCurve(configuration, dayAge, options.CurveSelectionMode);
        var weatherCurve = VentilationCurveResolver.ResolveWeatherCurve(configuration, dayAge, options.CurveSelectionMode);
        var ventilationCurve = VentilationCurveResolver.ResolveVentilationCurve(configuration, dayAge, options.CurveSelectionMode);
        var weightCurve = VentilationCurveResolver.ResolveWeightCurve(configuration, dayAge, options.CurveSelectionMode);
        var respiratoryCurve = VentilationCurveResolver.ResolveRespiratoryCurve(configuration, dayAge, options.CurveSelectionMode);
        var respiratoryPoint = VentilationCurveResolver.ResolveRespiratoryPoint(respiratoryCurve, snapshot.OutdoorTemp, options.CurveSelectionMode);
        var targetTemperature = temperatureCurve?.TargetTemperature;
        double? comfortTemperature = temperatureCurve is null
            ? null
            : temperatureCurve.TargetTemperature + temperatureCurve.ComfortTemperatureDeviation + rectification.ComfortTemperatureRect;
        double? startLongWindTemperature = temperatureCurve is null
            ? null
            : temperatureCurve.TargetTemperature + temperatureCurve.StartLongWindTemperatureDeviation + rectification.StartLongWindTempDeviationRect;
        int? transitionalMinAirVolume = ventilationCurve is null ? null : ventilationCurve.TranVentMinValue + rectification.TranVentMinValueRect;
        int? transitionalMaxAirVolume = ventilationCurve is null ? null : ventilationCurve.TranVentMaxValue + rectification.TranVentMaxValueRect;
        var minimumLongitudinalStartDeviation = configuration.Ventilation.LongitudinalLevels.Count == 0
            ? (double?)null
            : configuration.Ventilation.LongitudinalLevels.Min(item => item.StartTempDeviation);
        double? longitudinalOutdoorTemperatureThreshold = ventilationCurve is null
            ? null
            : ventilationCurve.LongVentLevelLimit + configuration.Ventilation.Strategy.LongitudinalVentilation.OutLowTempLimitDeviation;
        var longitudinalExitTemperatureThreshold = startLongWindTemperature is null || minimumLongitudinalStartDeviation is null
            ? null
            : startLongWindTemperature + minimumLongitudinalStartDeviation + configuration.Ventilation.Strategy.LongitudinalVentilation.ExitTempDeviation;

        double? rawMinVentilationBase = weightCurve is null || respiratoryPoint is null
            ? null
            : currentQuantity * weightCurve.Weight * respiratoryPoint.TargetValue;
        double? resolvedMinVentilationBase = weightCurve is null || respiratoryPoint is null
            ? null
            : currentQuantity * weightCurve.Weight * (respiratoryPoint.TargetValue + rectification.MiniRespiratoryCapacityRect);
        double? correctedMinimumVentilationBase = resolvedMinVentilationBase is null
            ? null
            : resolvedMinVentilationBase.Value + rectification.MiniVentilationQuantityRect;
        var transitionalTargetPressure = ResolveTransitionalTargetPressure(configuration.Ventilation.NegativePressure.Transitional, snapshot.OutdoorTemp, snapshot.IndoorAvgTemp);
        double? longitudinalTargetPressure = configuration.Ventilation.NegativePressure.Longitudinal.IsActive
            ? configuration.Ventilation.NegativePressure.Longitudinal.TargetPressure
            : null;

        return new ResolvedVentilationContext
        {
            DayAge = dayAge,
            CurrentQuantity = currentQuantity,
            TemperatureCurve = temperatureCurve,
            WeatherCurve = weatherCurve,
            VentilationCurve = ventilationCurve,
            RespiratoryCurve = respiratoryCurve,
            RespiratoryPoint = respiratoryPoint,
            WeightCurve = weightCurve,
            TargetTemperature = targetTemperature,
            ComfortTemperature = comfortTemperature,
            StartLongWindTemperature = startLongWindTemperature,
            LongitudinalOutdoorTemperatureThreshold = longitudinalOutdoorTemperatureThreshold,
            LongitudinalExitTemperatureThreshold = longitudinalExitTemperatureThreshold,
            TransitionalMinAirVolume = transitionalMinAirVolume,
            TransitionalMaxAirVolume = transitionalMaxAirVolume,
            MaxAirVolumeLimit = ventilationCurve?.MaxValueLimit,
            LongitudinalLevelLimitTemperature = ventilationCurve?.LongVentLevelLimit,
            HumidityHeatCompensationCoefficient = weatherCurve?.HumidityHeatCompCoefficient,
            AirCoolingCompensationCoefficient = weatherCurve?.AirCoolingCompCoefficient,
            MinimumVentilationBaseRaw = rawMinVentilationBase,
            MinimumVentilationBaseAfterRespiratoryRect = resolvedMinVentilationBase,
            MinimumVentilationBase = correctedMinimumVentilationBase,
            CO2UpperLimit = weatherCurve?.CO2UpperLimit,
            CO2LowerLimit = weatherCurve?.CO2LowerLimit,
            NH3UpperLimit = weatherCurve?.NH3UpperLimit,
            TargetHumidity = weatherCurve?.TargetHumidity,
            TransitionalTargetPressure = transitionalTargetPressure,
            LongitudinalTargetPressure = longitudinalTargetPressure
        };
    }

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

        var ratio = Math.Clamp((currentValue - lowPoint) / (highPoint - lowPoint), 0, 1);
        return lowValue + ((highValue - lowValue) * ratio);
    }
}
