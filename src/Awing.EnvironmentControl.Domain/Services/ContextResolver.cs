using Awing.EnvironmentControl.Domain.Models;

namespace Awing.EnvironmentControl.Domain.Services;

public sealed class ContextResolver
{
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

        double? rawMinVentilationBase = weightCurve is null || respiratoryPoint is null
            ? null
            : currentQuantity * weightCurve.Weight * respiratoryPoint.TargetValue;
        double? resolvedMinVentilationBase = weightCurve is null || respiratoryPoint is null
            ? null
            : currentQuantity * weightCurve.Weight * (respiratoryPoint.TargetValue + rectification.MiniRespiratoryCapacityRect);
        double? correctedMinimumVentilationBase = resolvedMinVentilationBase is null
            ? null
            : resolvedMinVentilationBase.Value + rectification.MiniVentilationQuantityRect;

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
            ComfortTemperature = temperatureCurve?.ComfortTemperature + rectification.ComfortTemperatureRect,
            StartLongWindTemperature = temperatureCurve?.StartLongWindTemperature + rectification.StartLongWindTempDeviationRect,
            TransitionalMinAirVolume = ventilationCurve is null ? null : ventilationCurve.TranVentMinValue + rectification.TranVentMinValueRect,
            TransitionalMaxAirVolume = ventilationCurve is null ? null : ventilationCurve.TranVentMaxValue + rectification.TranVentMaxValueRect,
            MaxAirVolumeLimit = ventilationCurve?.MaxValueLimit,
            LongitudinalLevelLimitTemperature = ventilationCurve?.LongVentLevelLimit,
            MinimumVentilationBaseRaw = rawMinVentilationBase,
            MinimumVentilationBase = correctedMinimumVentilationBase,
            CO2UpperLimit = weatherCurve?.CO2UpperLimit,
            CO2LowerLimit = weatherCurve?.CO2LowerLimit,
            NH3UpperLimit = weatherCurve?.NH3UpperLimit,
            TargetHumidity = weatherCurve?.TargetHumidity
        };
    }
}
