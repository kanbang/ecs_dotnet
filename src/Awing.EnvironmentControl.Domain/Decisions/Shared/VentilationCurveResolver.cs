using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Decisions.Shared;
/// <summary>
/// 通用曲线解析器。
/// 负责把“按日龄/按数值”配置表解析成当前拍需要的命中点，供 Legacy、StateMachine、Analysis、Context 共用。
/// </summary>
internal static class VentilationCurveResolver
{
    /// <summary>
    /// 解析温度曲线。
    /// 返回的仍是原始曲线点或插值点，后续绝对温度阈值由 ContextResolver 叠加修正量后再生成。
    /// </summary>
    public static DayAgeTemperatureCurveEntry? ResolveTemperatureCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        SelectByDayAge(
            configuration.Ventilation.DayAgeTemperatureCurves,
            dayAge,
            item => item.DayAge,
            mode,
            InterpolateTemperatureCurve);

    public static DayAgeWeatherCurveEntry? ResolveWeatherCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        SelectByDayAge(
            configuration.Ventilation.DayAgeWeatherCurves,
            dayAge,
            item => item.DayAge,
            mode,
            InterpolateWeatherCurve);

    public static DayAgeVentilationCurveEntry? ResolveVentilationCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        SelectByDayAge(
            configuration.Ventilation.DayAgeVentilationCurves,
            dayAge,
            item => item.DayAge,
            mode,
            InterpolateVentilationCurve);

    public static DayAgeWeightCurveEntry? ResolveWeightCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        SelectByDayAge(
            configuration.Ventilation.DayAgeWeightCurves,
            dayAge,
            item => item.DayAge,
            mode,
            InterpolateWeightCurve);

    public static DayAgeRespiratoryCurveEntry? ResolveRespiratoryCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        SelectByDayAge(
            configuration.Ventilation.DayAgeRespiratoryCurves,
            dayAge,
            item => item.DayAge,
            mode,
            InterpolateRespiratoryCurve);

    /// <summary>
    /// 从已命中的呼吸量曲线中，再按室外温度选取具体点。
    /// </summary>
    public static OutdoorRespiratoryPoint? ResolveRespiratoryPoint(
        DayAgeRespiratoryCurveEntry? curve,
        double? outdoorTemperature,
        DayAgeSelectionMode mode)
    {
        if (curve is null || curve.Points.Count == 0)
        {
            return null;
        }

        if (outdoorTemperature is null)
        {
            return curve.Points.FirstOrDefault();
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

    /// <summary>
    /// 按日龄解析对象列表的统一入口。
    /// </summary>
    public static T? SelectByDayAge<T>(
        IReadOnlyList<T> items,
        int dayAge,
        Func<T, int> dayAgeSelector,
        DayAgeSelectionMode mode = DayAgeSelectionMode.MaxBelowOrEqual,
        Func<T, T, double, T>? interpolator = null)
        where T : class =>
        SelectByNumeric(items, dayAge, item => (double)dayAgeSelector(item), mode, interpolator);

    /// <summary>
    /// 按数值解析对象列表的统一入口。
    /// 这是所有“最近值/上下界/线性插值”策略的真正实现核心。
    /// </summary>
    public static T? SelectByNumeric<T>(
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

    public static double Clamp(double value, double min, double max) =>
        Math.Max(min, Math.Min(max, value));

    public static bool IsDayAgeInRange(int dayAge, int? startDayAge, int? stopDayAge)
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

    public static bool IsTimeWindowActive(string? startTime, string? stopTime, TimeSpan currentTime)
    {
        var hasStart = TimeSpan.TryParseExact(startTime, @"hh\:mm", null, out var start);
        var hasStop = TimeSpan.TryParseExact(stopTime, @"hh\:mm", null, out var stop);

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

        return interpolator(lower, upper, (targetValue - lowerValue) / (upperValue - lowerValue));
    }

    private static T FindNearest<T>(IReadOnlyList<T> ordered, double targetValue, Func<T, double> valueSelector)
        where T : class =>
        ordered
            .OrderBy(item => Math.Abs(valueSelector(item) - targetValue))
            .ThenBy(valueSelector)
            .First();

    private static DayAgeTemperatureCurveEntry InterpolateTemperatureCurve(
        DayAgeTemperatureCurveEntry lower,
        DayAgeTemperatureCurveEntry upper,
        double ratio) =>
        new()
        {
            DayAge = InterpolateInt(lower.DayAge, upper.DayAge, ratio),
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
            DayAge = InterpolateInt(lower.DayAge, upper.DayAge, ratio),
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
            DayAge = InterpolateInt(lower.DayAge, upper.DayAge, ratio),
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
            DayAge = InterpolateInt(lower.DayAge, upper.DayAge, ratio),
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
        for (var index = 0; index < lower.Points.Count; index++)
        {
            var lowerPoint = lower.Points[index];
            var upperPoint = upper.Points[index];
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
            DayAge = InterpolateInt(lower.DayAge, upper.DayAge, ratio),
            Points = points
        };
    }

    private static int InterpolateInt(int lower, int upper, double ratio) =>
        (int)Math.Round(InterpolateDouble(lower, upper, ratio), MidpointRounding.AwayFromZero);

    private static double InterpolateDouble(double lower, double upper, double ratio) =>
        lower + ((upper - lower) * ratio);
}
