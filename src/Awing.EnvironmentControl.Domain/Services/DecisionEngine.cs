using Awing.EnvironmentControl.Domain.Models;

namespace Awing.EnvironmentControl.Domain.Services;

public sealed class DecisionEngine
{
    public VentilationDecision Decide(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context)
    {
        var ventilation = configuration.Ventilation;
        var triggeredRules = new List<string>();

        var longitudinalEligible = IsLongitudinalEligible(configuration, snapshot, context, triggeredRules);
        var mode = ResolveMode(snapshot.IndoorAvgTemp, context.ComfortTemperature, longitudinalEligible);

        var baseAirVolume = mode switch
        {
            VentilationMode.LongitudinalVentilation => ResolveLongitudinalBaseAirVolume(ventilation, snapshot, context),
            VentilationMode.TransitionalVentilation => ResolveTransitionalBaseAirVolume(configuration, snapshot, currentState, context, applySmoothing: false),
            _ => ResolveMinimumBaseAirVolume(configuration, snapshot, currentState, context)
        };

        var gasAdjustedAirVolume = ResolveGasAdjustedAirVolume(configuration, snapshot, mode, baseAirVolume, context, triggeredRules);
        var dehumidifiedAirVolume = gasAdjustedAirVolume is null
            ? ResolveDehumidifiedAirVolume(configuration, snapshot, baseAirVolume, context, triggeredRules)
            : null;

        var noCorrectionApplied = gasAdjustedAirVolume is null && dehumidifiedAirVolume is null;
        if (mode == VentilationMode.TransitionalVentilation && noCorrectionApplied)
        {
            baseAirVolume = ResolveTransitionalBaseAirVolume(configuration, snapshot, currentState, context, applySmoothing: true);
        }

        var correctedAirVolume = gasAdjustedAirVolume ?? dehumidifiedAirVolume ?? baseAirVolume;
        var finalDemandAirVolume = correctedAirVolume;
        var executionTarget = ResolveExecutionTarget(configuration, mode, finalDemandAirVolume, context);
        var executionPhase = ResolveExecutionPhase(currentState, mode, executionTarget.LevelName, finalDemandAirVolume);

        var reason = BuildReason(mode, longitudinalEligible, triggeredRules, snapshot, context);

        return new VentilationDecision
        {
            Mode = mode,
            BaseAirVolume = baseAirVolume,
            CorrectedAirVolume = correctedAirVolume,
            FinalDemandAirVolume = finalDemandAirVolume,
            TargetLevel = executionTarget.LevelName,
            ExecutionPhase = executionPhase,
            Reason = reason,
            TriggeredRules = triggeredRules,
            ExecutionTarget = executionTarget
        };
    }

    private static bool IsLongitudinalEligible(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        ResolvedVentilationContext context,
        ICollection<string> triggeredRules)
    {
        if (!snapshot.AllowLongitudinalVentilation)
        {
            return false;
        }

        var strategy = configuration.Ventilation.Strategy.LongitudinalVentilation;
        var outdoorThreshold = context.LongitudinalLevelLimitTemperature is null
            ? null
            : context.LongitudinalLevelLimitTemperature + strategy.OutLowTempLimitDeviation;

        var windSpeedSatisfied = snapshot.WindSpeed is null
            ? snapshot.AllowLongitudinalVentilation
            : snapshot.WindSpeed >= strategy.MinWindSpeedLimit;
        var outdoorSatisfied = outdoorThreshold is not null
            && snapshot.OutdoorTemp is not null
            && snapshot.OutdoorTemp > outdoorThreshold;
        var indoorSatisfied = context.StartLongWindTemperature is not null
            && snapshot.IndoorAvgTemp is not null
            && snapshot.IndoorAvgTemp >= context.StartLongWindTemperature;

        if (windSpeedSatisfied)
        {
            triggeredRules.Add("LongitudinalWindSpeedSatisfied");
        }

        if (outdoorSatisfied)
        {
            triggeredRules.Add("LongitudinalOutdoorTempSatisfied");
        }

        if (indoorSatisfied)
        {
            triggeredRules.Add("LongitudinalIndoorTempSatisfied");
        }

        return windSpeedSatisfied && outdoorSatisfied && indoorSatisfied;
    }

    private static VentilationMode ResolveMode(
        double? indoorAvgTemp,
        double? comfortTemperature,
        bool longitudinalEligible)
    {
        if (longitudinalEligible)
        {
            return VentilationMode.LongitudinalVentilation;
        }

        if (indoorAvgTemp is not null && comfortTemperature is not null && indoorAvgTemp <= comfortTemperature)
        {
            return VentilationMode.MiniVentilation;
        }

        return VentilationMode.TransitionalVentilation;
    }

    private static double ResolveMinimumBaseAirVolume(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context)
    {
        var minimumBase = context.MinimumVentilationBase ?? 0;
        var previousFinalDemand = currentState.PreviousFinalDemandAirVolume;
        if (previousFinalDemand is null || snapshot.IndoorAvgTemp is null || context.ComfortTemperature is null)
        {
            return minimumBase;
        }

        var variationRatio = ResolveMinimumVariationRatio(configuration, snapshot, context);
        if (variationRatio <= 0)
        {
            return Math.Max(previousFinalDemand.Value, minimumBase);
        }

        var candidate = snapshot.IndoorAvgTemp >= context.ComfortTemperature
            ? previousFinalDemand.Value * (1 + variationRatio)
            : previousFinalDemand.Value * (1 - variationRatio);

        return Math.Max(candidate, minimumBase);
    }

    private static double ResolveMinimumVariationRatio(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        ResolvedVentilationContext context)
    {
        if (snapshot.IndoorAvgTemp is null || context.ComfortTemperature is null || context.LongitudinalLevelLimitTemperature is null)
        {
            return 0;
        }

        var strategy = configuration.Ventilation.Strategy.MiniVentilation;
        var delta = Math.Abs(snapshot.IndoorAvgTemp.Value - context.ComfortTemperature.Value);
        if (delta <= strategy.MinTempChange)
        {
            return strategy.MinVariation / 100.0;
        }

        var availableRange = (context.LongitudinalLevelLimitTemperature.Value - context.ComfortTemperature.Value) - strategy.MinTempChange;
        if (availableRange <= 0)
        {
            return strategy.MaxVariation / 100.0;
        }

        var interpolatedVariation = strategy.MinVariation
            + ((strategy.MaxVariation - strategy.MinVariation) * (delta - strategy.MinTempChange) / availableRange);

        return VentilationCurveResolver.Clamp(interpolatedVariation, strategy.MinVariation, strategy.MaxVariation) / 100.0;
    }

    private static double ResolveTransitionalBaseAirVolume(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context,
        bool applySmoothing)
    {
        if (context.TransitionalMinAirVolume is null
            || context.TransitionalMaxAirVolume is null
            || snapshot.IndoorAvgTemp is null
            || context.ComfortTemperature is null
            || context.LongitudinalLevelLimitTemperature is null)
        {
            return 0;
        }

        var denominator = context.LongitudinalLevelLimitTemperature.Value - context.ComfortTemperature.Value;
        var ratio = denominator <= 0
            ? 0
            : VentilationCurveResolver.Clamp((snapshot.IndoorAvgTemp.Value - context.ComfortTemperature.Value) / denominator, 0, 1);

        var targetAirVolume = context.TransitionalMinAirVolume.Value
            + ((context.TransitionalMaxAirVolume.Value - context.TransitionalMinAirVolume.Value) * ratio);
        var cappedTargetAirVolume = context.MaxAirVolumeLimit is null
            ? targetAirVolume
            : Math.Min(targetAirVolume, context.MaxAirVolumeLimit.Value);

        if (!applySmoothing || currentState.PreviousFinalDemandAirVolume is null || currentState.PreviousFinalDemandAirVolume <= 0)
        {
            return cappedTargetAirVolume;
        }

        var strategy = configuration.Ventilation.Strategy.TransitionalVentilation;
        var requestedVariationRatio = Math.Abs(cappedTargetAirVolume - currentState.PreviousFinalDemandAirVolume.Value)
            / currentState.PreviousFinalDemandAirVolume.Value;
        var clampedVariationRatio = VentilationCurveResolver.Clamp(
            requestedVariationRatio,
            strategy.MinVariation / 100.0,
            strategy.MaxVariation / 100.0);

        return cappedTargetAirVolume >= currentState.PreviousFinalDemandAirVolume.Value
            ? currentState.PreviousFinalDemandAirVolume.Value * (1 + clampedVariationRatio)
            : currentState.PreviousFinalDemandAirVolume.Value * (1 - clampedVariationRatio);
    }

    private static double ResolveLongitudinalBaseAirVolume(
        VentilationBusinessConfiguration ventilation,
        EnvironmentControlSnapshot snapshot,
        ResolvedVentilationContext context)
    {
        var selectedLevel = ResolveLongitudinalLevel(ventilation.LongitudinalLevels, snapshot, context);
        if (selectedLevel is null)
        {
            return 0;
        }

        return context.MaxAirVolumeLimit is null
            ? selectedLevel.LevelAirVolume
            : Math.Min(selectedLevel.LevelAirVolume, context.MaxAirVolumeLimit.Value);
    }

    private static double? ResolveGasAdjustedAirVolume(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationMode mode,
        double? baseAirVolume,
        ResolvedVentilationContext context,
        ICollection<string> triggeredRules)
    {
        if (baseAirVolume is null)
        {
            return null;
        }

        var currentTime = snapshot.Timestamp.TimeOfDay;
        var co2Rule = configuration.Ventilation.GasRules
            .FirstOrDefault(rule => string.Equals(rule.GasType, "CO2", StringComparison.OrdinalIgnoreCase));
        var nh3Rule = configuration.Ventilation.GasRules
            .FirstOrDefault(rule => string.Equals(rule.GasType, "NH3", StringComparison.OrdinalIgnoreCase));

        var dayAge = context.DayAge;

        if (snapshot.CO2SensorAvailable
            && snapshot.CO2 is not null
            && context.CO2UpperLimit is not null
            && co2Rule is not null
            && VentilationCurveResolver.IsDayAgeInRange(dayAge, co2Rule.StartDayAge, co2Rule.StopDayAge)
            && VentilationCurveResolver.IsTimeWindowActive(co2Rule.StartTime, co2Rule.StopTime, currentTime))
        {
            var upperLimit = context.CO2UpperLimit.Value + co2Rule.UpperLimitDeviation;
            if (snapshot.CO2 > upperLimit)
            {
                triggeredRules.Add("CO2High");
                return baseAirVolume.Value * (1 + (co2Rule.ExceedUpperLimitAirVolumeAdd / 100.0));
            }

            if (mode != VentilationMode.LongitudinalVentilation
                && context.CO2LowerLimit is not null
                && co2Rule.LowerLimitDeviation is not null
                && co2Rule.UnderUpperLimitAirVolumeReduce is not null)
            {
                var lowerLimit = context.CO2LowerLimit.Value + co2Rule.LowerLimitDeviation.Value;
                if (snapshot.CO2 < lowerLimit)
                {
                    triggeredRules.Add("CO2Low");
                    return baseAirVolume.Value * (1 - (co2Rule.UnderUpperLimitAirVolumeReduce.Value / 100.0));
                }
            }
        }

        if (snapshot.NH3SensorAvailable
            && snapshot.NH3 is not null
            && context.NH3UpperLimit is not null
            && nh3Rule is not null
            && VentilationCurveResolver.IsDayAgeInRange(dayAge, nh3Rule.StartDayAge, nh3Rule.StopDayAge)
            && VentilationCurveResolver.IsTimeWindowActive(nh3Rule.StartTime, nh3Rule.StopTime, currentTime))
        {
            var upperLimit = context.NH3UpperLimit.Value + nh3Rule.UpperLimitDeviation;
            if (snapshot.NH3 > upperLimit)
            {
                triggeredRules.Add("NH3High");
                return baseAirVolume.Value * (1 + (nh3Rule.ExceedUpperLimitAirVolumeAdd / 100.0));
            }
        }

        return null;
    }

    private static double? ResolveDehumidifiedAirVolume(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        double? baseAirVolume,
        ResolvedVentilationContext context,
        ICollection<string> triggeredRules)
    {
        if (baseAirVolume is null
            || !snapshot.AllowDehumidification
            || !snapshot.HumiditySensorAvailable
            || snapshot.Humidity is null
            || context.TargetHumidity is null)
        {
            return null;
        }

        var dehumidification = configuration.Ventilation.Dehumidification;
        if (!dehumidification.EnabledStatus)
        {
            return null;
        }

        if (!VentilationCurveResolver.IsDayAgeInRange(context.DayAge, dehumidification.StartDayAge, dehumidification.StopDayAge)
            || !VentilationCurveResolver.IsTimeWindowActive(dehumidification.StartTime, dehumidification.StopTime, snapshot.Timestamp.TimeOfDay))
        {
            return null;
        }

        if (dehumidification.WHStopDisposeHumidity && snapshot.WetCurtainActive)
        {
            return null;
        }

        if (dehumidification.UnderHeatStopDisposeHumidity && snapshot.HeatingActive)
        {
            return null;
        }

        var humidityDeviation = snapshot.Humidity.Value - context.TargetHumidity.Value;
        if (humidityDeviation < dehumidification.StartDisposeHumidityDeviation)
        {
            return null;
        }

        triggeredRules.Add("Dehumidification");
        return baseAirVolume.Value * (1 + (dehumidification.DisposeHumidityAirVolumeAdd / 100.0));
    }

    private static VentilationExecutionTarget ResolveExecutionTarget(
        EnvironmentControlConfiguration configuration,
        VentilationMode mode,
        double finalDemandAirVolume,
        ResolvedVentilationContext context)
    {
        var ventilation = configuration.Ventilation;
        var cycleTime = mode == VentilationMode.LongitudinalVentilation
            ? ventilation.Strategy.OperatingModeCycle.LongCycleTime
            : ventilation.Strategy.OperatingModeCycle.TranMiniCycleTime;

        var transitionalLevel = mode == VentilationMode.LongitudinalVentilation
            ? null
            : ResolveTransitionalLevel(ventilation.TransitionalLevels, finalDemandAirVolume);
        var longitudinalLevel = mode == VentilationMode.LongitudinalVentilation
            ? ResolveLongitudinalLevel(ventilation.LongitudinalLevels, null, context, finalDemandAirVolume)
            : null;

        if (mode == VentilationMode.LongitudinalVentilation && longitudinalLevel is not null)
        {
            return new VentilationExecutionTarget
            {
                Mode = mode,
                LevelName = longitudinalLevel.LevelName,
                CycleTimeSeconds = cycleTime,
                MinimumOpenDurationSeconds = cycleTime,
                SustainAirVolume = longitudinalLevel.LevelAirVolume,
                VariableFanFrequency = ResolveVariableFanFrequency(longitudinalLevel.VariableFanUnitList, finalDemandAirVolume, longitudinalLevel.LevelAirVolume),
                FanOpenDurationSeconds = cycleTime,
                AlternateRunCount = longitudinalLevel.VenFanUnitList.Count,
                AirInletOpeningPercent = ResolveAirInletOpening(finalDemandAirVolume, longitudinalLevel.LevelAirVolume, longitudinalLevel.LevelAirVolume),
                PlannedAirVolume = longitudinalLevel.LevelAirVolume,
                LongitudinalLevel = longitudinalLevel
            };
        }

        var selectedLevel = transitionalLevel ?? ventilation.TransitionalLevels.OrderBy(level => level.Sort).FirstOrDefault();
        var minAirVolume = selectedLevel?.AirVolume.Count > 0 ? selectedLevel.AirVolume.Min() : 0;
        var maxAirVolume = selectedLevel?.AirVolume.Count > 0 ? selectedLevel.AirVolume.Max() : Math.Max(finalDemandAirVolume, minAirVolume);
        var plannedAirVolume = VentilationCurveResolver.Clamp(finalDemandAirVolume, minAirVolume, maxAirVolume);
        var sustainAirVolume = minAirVolume;
        var remainingAirVolume = Math.Max(plannedAirVolume - sustainAirVolume, 0);
        var variableFanFrequency = ResolveVariableFanFrequency(selectedLevel?.VariableFanUnitList, remainingAirVolume, Math.Max(maxAirVolume - sustainAirVolume, 1));
        var minimumOpenDuration = selectedLevel?.MinOpenDuration ?? configuration.Ventilation.Strategy.AirVolumeChangeLimit.FanUnitMinOpenTime;
        var fanOpenDuration = ResolveFanOpenDuration(cycleTime, minimumOpenDuration, plannedAirVolume, maxAirVolume);
        var alternateRunCount = ResolveAlternateRunCount(configuration, selectedLevel, plannedAirVolume, maxAirVolume);

        return new VentilationExecutionTarget
        {
            Mode = mode,
            LevelName = selectedLevel?.LevelName,
            CycleTimeSeconds = cycleTime,
            MinimumOpenDurationSeconds = minimumOpenDuration,
            SustainAirVolume = sustainAirVolume,
            VariableFanFrequency = variableFanFrequency,
            FanOpenDurationSeconds = fanOpenDuration,
            AlternateRunCount = alternateRunCount,
            AirInletOpeningPercent = ResolveAirInletOpening(plannedAirVolume, minAirVolume, maxAirVolume),
            PlannedAirVolume = plannedAirVolume,
            TransitionalLevel = selectedLevel
        };
    }

    private static TransitionalVentilationLevelConfiguration? ResolveTransitionalLevel(
        IReadOnlyList<TransitionalVentilationLevelConfiguration> levels,
        double targetAirVolume)
    {
        if (levels.Count == 0)
        {
            return null;
        }

        var ordered = levels.OrderBy(level => level.Sort).ToList();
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
            .OrderBy(level => Math.Abs(CalculateTransitionalMidpoint(level) - targetAirVolume))
            .ThenBy(level => level.Sort)
            .First();
    }

    private static double CalculateTransitionalMidpoint(TransitionalVentilationLevelConfiguration level) =>
        level.AirVolume.Count == 0
            ? 0
            : (level.AirVolume.Min() + level.AirVolume.Max()) / 2.0;

    private static LongitudinalVentilationLevelConfiguration? ResolveLongitudinalLevel(
        IReadOnlyList<LongitudinalVentilationLevelConfiguration> levels,
        EnvironmentControlSnapshot? snapshot,
        ResolvedVentilationContext context,
        double? fallbackAirVolume = null)
    {
        if (levels.Count == 0)
        {
            return null;
        }

        if (snapshot?.IndoorAvgTemp is null || context.LongitudinalLevelLimitTemperature is null)
        {
            return fallbackAirVolume is null
                ? levels.OrderBy(level => level.LevelAirVolume).First()
                : levels.OrderBy(level => Math.Abs(level.LevelAirVolume - fallbackAirVolume.Value)).First();
        }

        var eligible = levels
            .Where(level => snapshot.IndoorAvgTemp >= context.LongitudinalLevelLimitTemperature + level.StartTempDeviation)
            .OrderBy(level => level.LevelAirVolume)
            .ToList();

        if (eligible.Count > 0)
        {
            return eligible.Last();
        }

        return levels
            .OrderBy(level => Math.Abs((context.LongitudinalLevelLimitTemperature.Value + level.StartTempDeviation) - snapshot.IndoorAvgTemp.Value))
            .ThenBy(level => level.LevelAirVolume)
            .First();
    }

    private static int ResolveVariableFanFrequency(
        IReadOnlyList<VariableFanUnitConfiguration>? variableFans,
        double demandedAirVolume,
        double availableAirVolume)
    {
        if (variableFans is null || variableFans.Count == 0 || demandedAirVolume <= 0 || availableAirVolume <= 0)
        {
            return 0;
        }

        var maxConfiguredFrequency = variableFans.Max(item => item.OpenFrequency);
        if (maxConfiguredFrequency <= 0)
        {
            return 0;
        }

        var ratio = VentilationCurveResolver.Clamp(demandedAirVolume / availableAirVolume, 0, 1);
        return (int)Math.Round(maxConfiguredFrequency * ratio, MidpointRounding.AwayFromZero);
    }

    private static int ResolveFanOpenDuration(
        int cycleTimeSeconds,
        int minimumOpenDurationSeconds,
        double plannedAirVolume,
        double maxAirVolume)
    {
        if (cycleTimeSeconds <= 0)
        {
            return 0;
        }

        if (maxAirVolume <= 0)
        {
            return minimumOpenDurationSeconds;
        }

        var targetDuration = (int)Math.Round(cycleTimeSeconds * VentilationCurveResolver.Clamp(plannedAirVolume / maxAirVolume, 0, 1), MidpointRounding.AwayFromZero);
        return Math.Min(cycleTimeSeconds, Math.Max(minimumOpenDurationSeconds, targetDuration));
    }

    private static int ResolveAlternateRunCount(
        EnvironmentControlConfiguration configuration,
        TransitionalVentilationLevelConfiguration? level,
        double plannedAirVolume,
        double maxAirVolume)
    {
        var maxCount = Math.Max(configuration.Ventilation.Strategy.TransitionalVentilation.AlternateRunNum, 0);
        if (level is null || level.FanUnitList.Count == 0 || maxCount == 0 || maxAirVolume <= 0)
        {
            return 0;
        }

        var ratio = VentilationCurveResolver.Clamp(plannedAirVolume / maxAirVolume, 0, 1);
        return (int)Math.Round(maxCount * ratio, MidpointRounding.AwayFromZero);
    }

    private static double ResolveAirInletOpening(double plannedAirVolume, double minAirVolume, double maxAirVolume)
    {
        if (maxAirVolume <= minAirVolume)
        {
            return plannedAirVolume > 0 ? 100 : 0;
        }

        var ratio = VentilationCurveResolver.Clamp((plannedAirVolume - minAirVolume) / (maxAirVolume - minAirVolume), 0, 1);
        return Math.Round(ratio * 100, 2);
    }

    private static VentilationExecutionPhase ResolveExecutionPhase(
        VentilationControlState currentState,
        VentilationMode mode,
        string? targetLevel,
        double finalDemandAirVolume)
    {
        if (currentState.CurrentMode is null || currentState.CurrentLevel is null)
        {
            return VentilationExecutionPhase.Stabilizing;
        }

        if (currentState.CurrentMode != mode || !string.Equals(currentState.CurrentLevel, targetLevel, StringComparison.Ordinal))
        {
            return VentilationExecutionPhase.Stabilizing;
        }

        if (currentState.PreviousFinalDemandAirVolume is null)
        {
            return VentilationExecutionPhase.Holding;
        }

        var delta = finalDemandAirVolume - currentState.PreviousFinalDemandAirVolume.Value;
        var tolerance = Math.Max(currentState.PreviousFinalDemandAirVolume.Value * 0.01, 1);
        if (delta > tolerance)
        {
            return VentilationExecutionPhase.Upgrading;
        }

        if (delta < -tolerance)
        {
            return VentilationExecutionPhase.Downgrading;
        }

        return VentilationExecutionPhase.Holding;
    }

    private static string BuildReason(
        VentilationMode mode,
        bool longitudinalEligible,
        IEnumerable<string> triggeredRules,
        EnvironmentControlSnapshot snapshot,
        ResolvedVentilationContext context)
    {
        var modeReason = mode switch
        {
            VentilationMode.LongitudinalVentilation => "满足纵向通风进入条件。",
            VentilationMode.MiniVentilation => $"舍内平均温度 {Format(snapshot.IndoorAvgTemp)} <= 舒适温度 {Format(context.ComfortTemperature)}。",
            _ => $"舍内平均温度 {Format(snapshot.IndoorAvgTemp)} > 舒适温度 {Format(context.ComfortTemperature)}，且未满足纵向通风条件。"
        };

        var suffix = triggeredRules.Any()
            ? $" 触发规则: {string.Join(", ", triggeredRules.Distinct())}."
            : string.Empty;

        return modeReason + (mode != VentilationMode.LongitudinalVentilation && longitudinalEligible ? " 纵向条件接近满足。" : string.Empty) + suffix;
    }

    private static string Format(double? value) => value?.ToString("0.###") ?? "null";
}
