using Awing.EnvironmentControl.Domain.Models;

namespace Awing.EnvironmentControl.Domain.Services.StateMachine;

internal sealed class StateMachineDesiredModeResolver
{
    public VentilationMode Resolve(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context,
        ICollection<string> triggeredRules)
    {
        var strategy = configuration.Ventilation.Strategy.LongitudinalVentilation;
        var firstLongitudinalLevel = configuration.Ventilation.LongitudinalLevels
            .OrderBy(item => ExtractLevelIndex(item.LevelName))
            .FirstOrDefault();

        var windSpeedSatisfied = snapshot.WindSpeed is not null && snapshot.WindSpeed > strategy.MinWindSpeedLimit;
        var outdoorSatisfied = snapshot.OutdoorTemp is not null
            && context.StartLongWindTemperature is not null
            && snapshot.OutdoorTemp.Value > context.StartLongWindTemperature.Value + strategy.OutLowTempLimitDeviation;
        var indoorLowLimitSatisfied = snapshot.IndoorAvgTemp is not null && snapshot.IndoorAvgTemp > strategy.LowIndoorAvgTemp;
        var firstLevelSatisfied = snapshot.IndoorAvgTemp is not null
            && context.StartLongWindTemperature is not null
            && firstLongitudinalLevel is not null
            && snapshot.IndoorAvgTemp.Value > context.StartLongWindTemperature.Value + firstLongitudinalLevel.StartTempDeviation;

        if (windSpeedSatisfied)
        {
            triggeredRules.Add("LongitudinalWindSpeedSatisfied");
        }

        if (outdoorSatisfied)
        {
            triggeredRules.Add("LongitudinalOutdoorTempSatisfied");
        }

        if (indoorLowLimitSatisfied)
        {
            triggeredRules.Add("LongitudinalLowIndoorTempSatisfied");
        }

        if (firstLevelSatisfied)
        {
            triggeredRules.Add("LongitudinalFirstLevelSatisfied");
        }

        var eligible = snapshot.AllowLongitudinalVentilation
            && windSpeedSatisfied
            && outdoorSatisfied
            && indoorLowLimitSatisfied
            && firstLevelSatisfied;

        if (currentState.CurrentMode == VentilationMode.LongitudinalVentilation
            && context.LongitudinalExitTemperatureThreshold is not null
            && snapshot.IndoorAvgTemp is not null
            && snapshot.IndoorAvgTemp < context.LongitudinalExitTemperatureThreshold.Value)
        {
            eligible = false;
            triggeredRules.Add("LongitudinalExitTriggered");
        }

        if (eligible)
        {
            return VentilationMode.LongitudinalVentilation;
        }

        if (snapshot.IndoorAvgTemp is not null
            && context.ComfortTemperature is not null
            && snapshot.IndoorAvgTemp <= context.ComfortTemperature.Value)
        {
            return VentilationMode.MiniVentilation;
        }

        return VentilationMode.TransitionalVentilation;
    }

    private static int ExtractLevelIndex(string? levelName)
    {
        if (string.IsNullOrWhiteSpace(levelName))
        {
            return 0;
        }

        var digits = new string(levelName.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var value) ? value : 0;
    }
}

internal sealed class StateMachineAirVolumePipeline
{
    public StateMachineAirVolumeResult Calculate(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context,
        VentilationMode desiredMode,
        ICollection<string> triggeredRules)
    {
        var requestedBaseAirVolume = ResolveRequestedBaseAirVolume(configuration, snapshot, currentState, context, desiredMode, out var miniTrend);
        var correctedAirVolume = ResolveCorrectedAirVolume(configuration, snapshot, context, desiredMode, requestedBaseAirVolume, triggeredRules);
        var actualDemandAirVolume = ApplyAirVolumeChangeConstraint(configuration, snapshot, currentState, correctedAirVolume, desiredMode);

        return new StateMachineAirVolumeResult(
            requestedBaseAirVolume,
            correctedAirVolume,
            actualDemandAirVolume,
            miniTrend);
    }

    private static double ResolveRequestedBaseAirVolume(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context,
        VentilationMode desiredMode,
        out MiniVentilationTrendState? miniTrend)
    {
        miniTrend = null;

        return desiredMode switch
        {
            VentilationMode.MiniVentilation => ResolveMiniVentilationAirVolume(configuration, snapshot, currentState, context, out miniTrend),
            VentilationMode.TransitionalVentilation => ResolveTransitionalAirVolume(context, snapshot),
            VentilationMode.LongitudinalVentilation => ResolveLongitudinalAirVolume(configuration, context, snapshot),
            _ => 0
        };
    }

    private static double ResolveMiniVentilationAirVolume(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context,
        out MiniVentilationTrendState? miniTrend)
    {
        miniTrend = null;

        var baseAirVolume = context.MinimumVentilationBase ?? 0;
        if (currentState.PreviousFinalDemandAirVolume is null
            || currentState.PreviousFinalDemandAirVolume <= 0
            || currentState.PreviousIndoorAverageTemperature is null
            || snapshot.IndoorAvgTemp is null
            || context.TargetTemperature is null
            || context.ComfortTemperature is null)
        {
            return baseAirVolume;
        }

        if (snapshot.IndoorAvgTemp <= context.TargetTemperature
            || snapshot.IndoorAvgTemp > context.ComfortTemperature)
        {
            return baseAirVolume;
        }

        var strategy = configuration.Ventilation.Strategy.MiniVentilation;
        var minTempChange = strategy.AutoAdjust ? 0.1 : strategy.MinTempChange;
        var minVariation = strategy.AutoAdjust ? 1 : strategy.MinVariation;
        var maxVariation = strategy.AutoAdjust ? 15 : strategy.MaxVariation;
        var temperatureDiff = Math.Abs(snapshot.IndoorAvgTemp.Value - currentState.PreviousIndoorAverageTemperature.Value);

        if (temperatureDiff > 0 && temperatureDiff > minTempChange)
        {
            var comfortSpan = context.ComfortTemperature.Value - context.TargetTemperature.Value;
            var ratio = minVariation / 100.0;
            if (comfortSpan > minTempChange)
            {
                ratio = (minVariation / 100.0)
                    + (((maxVariation - minVariation) / 100.0) * (temperatureDiff - minTempChange) / (comfortSpan - minTempChange));
            }

            ratio = Math.Clamp(ratio, minVariation / 100.0, maxVariation / 100.0);
            return snapshot.IndoorAvgTemp.Value < currentState.PreviousIndoorAverageTemperature.Value
                ? currentState.PreviousFinalDemandAirVolume.Value * (1 - ratio)
                : currentState.PreviousFinalDemandAirVolume.Value * (1 + ratio);
        }

        var direction = snapshot.IndoorAvgTemp.Value > currentState.PreviousIndoorAverageTemperature.Value ? 1 :
            snapshot.IndoorAvgTemp.Value < currentState.PreviousIndoorAverageTemperature.Value ? -1 : 0;
        miniTrend = UpdateMiniTrend(currentState.MiniTrend, direction, snapshot.IndoorAvgTemp.Value);
        if (direction == 0)
        {
            return currentState.PreviousFinalDemandAirVolume.Value;
        }

        if (miniTrend is not null && miniTrend.Temperatures.Count >= 3)
        {
            var ratio = minVariation / 100.0;
            miniTrend = null;
            return direction > 0
                ? currentState.PreviousFinalDemandAirVolume.Value * (1 + ratio)
                : currentState.PreviousFinalDemandAirVolume.Value * (1 - ratio);
        }

        return currentState.PreviousFinalDemandAirVolume.Value;
    }

    private static double ResolveTransitionalAirVolume(
        ResolvedVentilationContext context,
        EnvironmentControlSnapshot snapshot)
    {
        if (context.TransitionalMinAirVolume is null
            || context.TransitionalMaxAirVolume is null
            || snapshot.IndoorAvgTemp is null
            || context.ComfortTemperature is null
            || context.StartLongWindTemperature is null)
        {
            return 0;
        }

        var denominator = context.StartLongWindTemperature.Value - context.ComfortTemperature.Value;
        if (denominator <= 0)
        {
            return context.TransitionalMinAirVolume.Value;
        }

        var ratio = Math.Clamp((snapshot.IndoorAvgTemp.Value - context.ComfortTemperature.Value) / denominator, 0, 1);
        var value = context.TransitionalMinAirVolume.Value
            + ((context.TransitionalMaxAirVolume.Value - context.TransitionalMinAirVolume.Value) * ratio);

        value = Math.Clamp(value, context.TransitionalMinAirVolume.Value, context.TransitionalMaxAirVolume.Value);
        return context.MaxAirVolumeLimit is null ? value : Math.Min(value, context.MaxAirVolumeLimit.Value);
    }

    private static double ResolveLongitudinalAirVolume(
        EnvironmentControlConfiguration configuration,
        ResolvedVentilationContext context,
        EnvironmentControlSnapshot snapshot)
    {
        var selectedLevel = StateMachineExecutionTargetResolver.ResolveLongitudinalLevelByTemperature(configuration, context, snapshot.IndoorAvgTemp);
        if (selectedLevel is null)
        {
            return 0;
        }

        return context.MaxAirVolumeLimit is null
            ? selectedLevel.LevelAirVolume
            : Math.Min(selectedLevel.LevelAirVolume, context.MaxAirVolumeLimit.Value);
    }

    private static double ResolveCorrectedAirVolume(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        ResolvedVentilationContext context,
        VentilationMode desiredMode,
        double requestedBaseAirVolume,
        ICollection<string> triggeredRules)
    {
        var gasAdjusted = ResolveGasAdjustedAirVolume(configuration, snapshot, desiredMode, requestedBaseAirVolume, context, triggeredRules);
        if (gasAdjusted is not null)
        {
            return gasAdjusted.Value;
        }

        var dehumidified = ResolveDehumidifiedAirVolume(configuration, snapshot, requestedBaseAirVolume, context, triggeredRules);
        if (dehumidified is not null)
        {
            return dehumidified.Value;
        }

        return requestedBaseAirVolume;
    }

    private static double? ResolveGasAdjustedAirVolume(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationMode mode,
        double baseAirVolume,
        ResolvedVentilationContext context,
        ICollection<string> triggeredRules)
    {
        var currentTime = snapshot.Timestamp.TimeOfDay;
        var co2Rule = configuration.Ventilation.GasRules.FirstOrDefault(rule => rule.GasKind == GasKind.CO2);
        var nh3Rule = configuration.Ventilation.GasRules.FirstOrDefault(rule => rule.GasKind == GasKind.NH3);

        if (snapshot.CO2SensorAvailable
            && snapshot.CO2 is not null
            && co2Rule is not null
            && context.CO2UpperLimit is not null
            && VentilationCurveResolver.IsDayAgeInRange(context.DayAge, co2Rule.StartDayAge, co2Rule.StopDayAge)
            && VentilationCurveResolver.IsTimeWindowActive(co2Rule.StartTime, co2Rule.StopTime, currentTime))
        {
            var upperLimit = context.CO2UpperLimit.Value + co2Rule.UpperLimitDeviation;
            if (snapshot.CO2 > upperLimit)
            {
                triggeredRules.Add("CO2High");
                return baseAirVolume * (1 + (co2Rule.ExceedUpperLimitAirVolumeAdd / 100.0));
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
                    return baseAirVolume * (1 - (co2Rule.UnderUpperLimitAirVolumeReduce.Value / 100.0));
                }
            }
        }

        if (snapshot.NH3SensorAvailable
            && snapshot.NH3 is not null
            && nh3Rule is not null
            && context.NH3UpperLimit is not null
            && VentilationCurveResolver.IsDayAgeInRange(context.DayAge, nh3Rule.StartDayAge, nh3Rule.StopDayAge)
            && VentilationCurveResolver.IsTimeWindowActive(nh3Rule.StartTime, nh3Rule.StopTime, currentTime))
        {
            var upperLimit = context.NH3UpperLimit.Value + nh3Rule.UpperLimitDeviation;
            if (snapshot.NH3 > upperLimit)
            {
                triggeredRules.Add("NH3High");
                return baseAirVolume * (1 + (nh3Rule.ExceedUpperLimitAirVolumeAdd / 100.0));
            }
        }

        return null;
    }

    private static double? ResolveDehumidifiedAirVolume(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        double baseAirVolume,
        ResolvedVentilationContext context,
        ICollection<string> triggeredRules)
    {
        if (!snapshot.AllowDehumidification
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

        if ((dehumidification.WHStopDisposeHumidity && snapshot.WetCurtainActive)
            || (dehumidification.UnderHeatStopDisposeHumidity && snapshot.HeatingActive))
        {
            return null;
        }

        if (snapshot.Humidity.Value - context.TargetHumidity.Value < dehumidification.StartDisposeHumidityDeviation)
        {
            return null;
        }

        triggeredRules.Add("Dehumidification");
        return baseAirVolume * (1 + (dehumidification.DisposeHumidityAirVolumeAdd / 100.0));
    }

    private static double ApplyAirVolumeChangeConstraint(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        double requestedAirVolume,
        VentilationMode desiredMode)
    {
        if (currentState.PreviousFinalDemandAirVolume is null || currentState.PreviousFinalDemandAirVolume <= 0)
        {
            return requestedAirVolume;
        }

        var previous = currentState.PreviousFinalDemandAirVolume.Value;
        var delta = requestedAirVolume - previous;
        if (Math.Abs(delta) < 1)
        {
            return requestedAirVolume;
        }

        var delaySeconds = delta >= 0
            ? configuration.Ventilation.Strategy.AirVolumeChangeLimit.UpgradeDelayTime
            : configuration.Ventilation.Strategy.AirVolumeChangeLimit.DownGradeDelayTime;
        if (currentState.LastAirVolumeChangeTimestamp is not null
            && snapshot.Timestamp < currentState.LastAirVolumeChangeTimestamp.Value.AddSeconds(delaySeconds))
        {
            return previous;
        }

        if (desiredMode == VentilationMode.MiniVentilation)
        {
            return requestedAirVolume;
        }

        var strategy = configuration.Ventilation.Strategy.TransitionalVentilation;
        var minVariation = (strategy.AutoAdjust ? 1 : strategy.MinVariation) / 100.0;
        var maxVariation = (strategy.AutoAdjust ? 25 : strategy.MaxVariation) / 100.0;
        var requestedRatio = Math.Abs(requestedAirVolume - previous) / previous;
        if (requestedRatio < minVariation)
        {
            return previous;
        }

        var effectiveRatio = Math.Min(requestedRatio, maxVariation);
        return requestedAirVolume > previous
            ? previous * (1 + effectiveRatio)
            : previous * (1 - effectiveRatio);
    }

    internal static MiniVentilationTrendState? UpdateMiniTrend(
        MiniVentilationTrendState? existing,
        int direction,
        double temperature)
    {
        if (direction == 0)
        {
            return null;
        }

        var temperatures = existing is not null && existing.Direction == direction
            ? existing.Temperatures.ToList()
            : new List<double>();

        temperatures.Add(temperature);
        while (temperatures.Count > 3)
        {
            temperatures.RemoveAt(0);
        }

        return new MiniVentilationTrendState
        {
            Direction = direction,
            Temperatures = temperatures
        };
    }
}

internal sealed record StateMachineAirVolumeResult(
    double BaseAirVolume,
    double CorrectedAirVolume,
    double EffectiveDemandAirVolume,
    MiniVentilationTrendState? MiniTrend);

internal sealed class StateMachineSelectionResolver
{
    private readonly IncrementalModeTransitionRule _stepRule;

    public StateMachineSelectionResolver(IncrementalModeTransitionRule stepRule)
    {
        _stepRule = stepRule;
    }

    public StateMachineSelectionResult Resolve(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context,
        VentilationMode desiredMode,
        double actualDemandAirVolume,
        VentilationExecutionTarget requestedTarget,
        MiniVentilationTrendState? miniTrend)
    {
        if (currentState.CurrentMode is null)
        {
            return desiredMode == VentilationMode.LongitudinalVentilation
                ? CreateSelection(
                    VentilationMode.TransitionalVentilation,
                    StateMachineExecutionTargetResolver.GetFirstTransitionalLevel(configuration),
                    StateMachineExecutionTargetResolver.GetFirstTransitionalLevel(configuration),
                    actualDemandAirVolume,
                    miniTrend ?? currentState.MiniTrend,
                    null,
                    null,
                    null)
                : CreateSelection(
                    desiredMode,
                    requestedTarget.LevelName,
                    requestedTarget.LevelName,
                    actualDemandAirVolume,
                    miniTrend ?? currentState.MiniTrend,
                    null,
                    null,
                    null);
        }

        if (currentState.CurrentMode == desiredMode)
        {
            return desiredMode == VentilationMode.LongitudinalVentilation
                ? ResolveSameModeLongitudinalSelection(configuration, snapshot, currentState, context, actualDemandAirVolume, requestedTarget.LevelName, miniTrend)
                : ResolveSameModeTranMiniSelection(configuration, snapshot, currentState, actualDemandAirVolume, requestedTarget.LevelName, miniTrend);
        }

        return ResolveCrossModeSelection(configuration, snapshot, currentState, desiredMode, actualDemandAirVolume, miniTrend);
    }

    private static StateMachineSelectionResult ResolveSameModeTranMiniSelection(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        double requestedAirVolume,
        string? requestedLevel,
        MiniVentilationTrendState? miniTrend)
    {
        if (string.IsNullOrWhiteSpace(requestedLevel)
            || string.IsNullOrWhiteSpace(currentState.CurrentLevel)
            || string.Equals(requestedLevel, currentState.CurrentLevel, StringComparison.Ordinal))
        {
            return CreateSelection(
                currentState.CurrentMode ?? VentilationMode.TransitionalVentilation,
                requestedLevel ?? currentState.CurrentLevel,
                requestedLevel ?? currentState.CurrentLevel,
                requestedAirVolume,
                miniTrend ?? currentState.MiniTrend,
                null,
                null,
                null);
        }

        var direction = CompareLevel(requestedLevel, currentState.CurrentLevel);
        var trend = UpdateAdjustmentTrend(currentState.TranMiniAdjustmentTrend, direction, snapshot.Timestamp, requestedAirVolume);
        var delayTime = direction > 0
            ? configuration.Ventilation.Strategy.AirVolumeChangeLimit.UpgradeDelayTime
            : configuration.Ventilation.Strategy.AirVolumeChangeLimit.DownGradeDelayTime;

        if (trend is not null && snapshot.Timestamp < trend.StartTime.AddSeconds(delayTime))
        {
            return CreateSelection(
                currentState.CurrentMode ?? VentilationMode.TransitionalVentilation,
                currentState.CurrentLevel,
                requestedLevel,
                currentState.PreviousFinalDemandAirVolume ?? requestedAirVolume,
                miniTrend ?? currentState.MiniTrend,
                trend,
                null,
                null);
        }

        var averagedDemand = trend is null || trend.Samples.Count == 0
            ? requestedAirVolume
            : AverageWithoutExtremes(trend.Samples);
        var nextLevel = ResolveAdjacentTransitionalLevel(configuration, currentState.CurrentLevel, requestedLevel);

        return CreateSelection(
            currentState.CurrentMode ?? VentilationMode.TransitionalVentilation,
            nextLevel,
            requestedLevel,
            averagedDemand,
            miniTrend ?? currentState.MiniTrend,
            null,
            null,
            null);
    }

    private static StateMachineSelectionResult ResolveSameModeLongitudinalSelection(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context,
        double requestedAirVolume,
        string? requestedLevel,
        MiniVentilationTrendState? miniTrend)
    {
        if (string.IsNullOrWhiteSpace(requestedLevel)
            || string.IsNullOrWhiteSpace(currentState.CurrentLevel)
            || string.Equals(requestedLevel, currentState.CurrentLevel, StringComparison.Ordinal)
            || snapshot.IndoorAvgTemp is null)
        {
            return CreateSelection(
                VentilationMode.LongitudinalVentilation,
                requestedLevel ?? currentState.CurrentLevel,
                requestedLevel ?? currentState.CurrentLevel,
                requestedAirVolume,
                miniTrend ?? currentState.MiniTrend,
                null,
                null,
                null);
        }

        var direction = CompareLevel(requestedLevel, currentState.CurrentLevel);
        var trend = UpdateAdjustmentTrend(currentState.LongitudinalAdjustmentTrend, direction, snapshot.Timestamp, snapshot.IndoorAvgTemp.Value);
        var delayTime = direction > 0
            ? configuration.Ventilation.Strategy.AirVolumeChangeLimit.UpgradeDelayTime
            : configuration.Ventilation.Strategy.AirVolumeChangeLimit.DownGradeDelayTime;

        if (trend is not null && snapshot.Timestamp < trend.StartTime.AddSeconds(delayTime))
        {
            return CreateSelection(
                VentilationMode.LongitudinalVentilation,
                currentState.CurrentLevel,
                requestedLevel,
                currentState.PreviousFinalDemandAirVolume ?? requestedAirVolume,
                miniTrend ?? currentState.MiniTrend,
                null,
                trend,
                null);
        }

        var averagedIndoorTemp = trend is null || trend.Samples.Count == 0
            ? snapshot.IndoorAvgTemp.Value
            : AverageWithoutExtremes(trend.Samples);
        var resolvedRequestedLevel = StateMachineExecutionTargetResolver.ResolveLongitudinalLevelByTemperature(configuration, context, averagedIndoorTemp)?.LevelName
            ?? requestedLevel;
        var nextLevel = ResolveAdjacentLongitudinalLevel(configuration, currentState.CurrentLevel, resolvedRequestedLevel);

        return CreateSelection(
            VentilationMode.LongitudinalVentilation,
            nextLevel,
            requestedLevel,
            requestedAirVolume,
            miniTrend ?? currentState.MiniTrend,
            null,
            null,
            null);
    }

    private StateMachineSelectionResult ResolveCrossModeSelection(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        VentilationMode desiredMode,
        double requestedAirVolume,
        MiniVentilationTrendState? miniTrend)
    {
        if (currentState.CurrentMode is null)
        {
            return CreateSelection(desiredMode, null, null, requestedAirVolume, miniTrend ?? currentState.MiniTrend, null, null, null);
        }

        var currentMode = currentState.CurrentMode.Value;
        var tracker = currentState.CrossModeTransition;
        if (tracker is null
            || tracker.SourceMode != currentMode
            || tracker.TargetMode != desiredMode)
        {
            tracker = new CrossModeTransitionState
            {
                StartTime = snapshot.Timestamp,
                SourceMode = currentMode,
                TargetMode = desiredMode
            };
        }

        var upgrading = GetModeRank(desiredMode) > GetModeRank(currentMode);
        var delayTime = upgrading
            ? configuration.Ventilation.Strategy.AirVolumeChangeLimit.UpgradeDelayTime
            : configuration.Ventilation.Strategy.AirVolumeChangeLimit.DownGradeDelayTime;

        if (snapshot.Timestamp < tracker.StartTime.AddSeconds(delayTime))
        {
            return CreateSelection(
                currentMode,
                currentState.CurrentLevel,
                currentState.CurrentLevel,
                currentState.PreviousFinalDemandAirVolume ?? requestedAirVolume,
                miniTrend ?? currentState.MiniTrend,
                null,
                null,
                tracker);
        }

        var transition = _stepRule.Evaluate(
            configuration,
            currentMode,
            currentState.CurrentLevel,
            desiredMode);

        return CreateSelection(
            transition.NextMode,
            transition.NextLevel,
            transition.NextLevel,
            requestedAirVolume,
            miniTrend ?? currentState.MiniTrend,
            null,
            null,
            null);
    }

    internal static StateMachineSelectionResult CreateSelection(
        VentilationMode mode,
        string? levelName,
        string? requestedLevelName,
        double effectiveDemandAirVolume,
        MiniVentilationTrendState? miniTrend,
        VentilationAdjustmentTrendState? tranMiniAdjustmentTrend,
        VentilationAdjustmentTrendState? longitudinalAdjustmentTrend,
        CrossModeTransitionState? crossModeTransition) =>
        new(
            mode,
            levelName,
            requestedLevelName,
            effectiveDemandAirVolume,
            miniTrend,
            tranMiniAdjustmentTrend,
            longitudinalAdjustmentTrend,
            crossModeTransition);

    internal static VentilationAdjustmentTrendState? UpdateAdjustmentTrend(
        VentilationAdjustmentTrendState? existing,
        int direction,
        DateTimeOffset timestamp,
        double sample)
    {
        if (direction == 0)
        {
            return null;
        }

        var samples = existing is not null && existing.Direction == direction
            ? existing.Samples.ToList()
            : new List<double>();

        samples.Add(sample);
        return new VentilationAdjustmentTrendState
        {
            StartTime = existing is not null && existing.Direction == direction ? existing.StartTime : timestamp,
            Direction = direction,
            Samples = samples
        };
    }

    private static double AverageWithoutExtremes(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        var ordered = values.OrderBy(value => value).ToList();
        if (ordered.Count >= 3)
        {
            ordered.RemoveAt(0);
            ordered.RemoveAt(ordered.Count - 1);
        }

        return ordered.Average();
    }

    private static string? ResolveAdjacentTransitionalLevel(
        EnvironmentControlConfiguration configuration,
        string? currentLevel,
        string? desiredLevel)
    {
        var ordered = configuration.Ventilation.TransitionalLevels
            .OrderBy(item => item.Sort)
            .Select(item => item.LevelName)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Cast<string>()
            .ToList();
        return ResolveAdjacentLevel(ordered, currentLevel, desiredLevel);
    }

    private static string? ResolveAdjacentLongitudinalLevel(
        EnvironmentControlConfiguration configuration,
        string? currentLevel,
        string? desiredLevel)
    {
        var ordered = configuration.Ventilation.LongitudinalLevels
            .OrderBy(item => ExtractLevelIndex(item.LevelName))
            .Select(item => item.LevelName)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Cast<string>()
            .ToList();
        return ResolveAdjacentLevel(ordered, currentLevel, desiredLevel);
    }

    private static string? ResolveAdjacentLevel(IReadOnlyList<string> orderedLevels, string? currentLevel, string? desiredLevel)
    {
        if (orderedLevels.Count == 0 || string.IsNullOrWhiteSpace(desiredLevel))
        {
            return desiredLevel;
        }

        var desiredIndex = FindLevelIndex(orderedLevels, desiredLevel);
        if (desiredIndex < 0)
        {
            return desiredLevel;
        }

        if (string.IsNullOrWhiteSpace(currentLevel))
        {
            return orderedLevels[Math.Min(desiredIndex, orderedLevels.Count - 1)];
        }

        var currentIndex = FindLevelIndex(orderedLevels, currentLevel);
        if (currentIndex < 0)
        {
            return orderedLevels[Math.Min(desiredIndex, orderedLevels.Count - 1)];
        }

        if (currentIndex == desiredIndex)
        {
            return orderedLevels[currentIndex];
        }

        return desiredIndex > currentIndex
            ? orderedLevels[Math.Min(currentIndex + 1, orderedLevels.Count - 1)]
            : orderedLevels[Math.Max(currentIndex - 1, 0)];
    }

    private static int FindLevelIndex(IReadOnlyList<string> orderedLevels, string? levelName)
    {
        for (var index = 0; index < orderedLevels.Count; index++)
        {
            if (string.Equals(orderedLevels[index], levelName, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private static int CompareLevel(string? targetLevel, string? currentLevel) =>
        Math.Sign(ExtractLevelIndex(targetLevel) - ExtractLevelIndex(currentLevel));

    private static int ExtractLevelIndex(string? levelName)
    {
        if (string.IsNullOrWhiteSpace(levelName))
        {
            return 0;
        }

        var digits = new string(levelName.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var value) ? value : 0;
    }

    private static int GetModeRank(VentilationMode mode) =>
        mode switch
        {
            VentilationMode.MiniVentilation => 0,
            VentilationMode.TransitionalVentilation => 1,
            VentilationMode.LongitudinalVentilation => 2,
            _ => 0
        };
}

internal sealed record StateMachineSelectionResult(
    VentilationMode Mode,
    string? LevelName,
    string? RequestedLevelName,
    double EffectiveDemandAirVolume,
    MiniVentilationTrendState? MiniTrend,
    VentilationAdjustmentTrendState? TranMiniAdjustmentTrend,
    VentilationAdjustmentTrendState? LongitudinalAdjustmentTrend,
    CrossModeTransitionState? CrossModeTransition);

internal sealed class StateMachineExecutionTargetResolver
{
    public VentilationExecutionTarget Resolve(
        EnvironmentControlConfiguration configuration,
        VentilationMode mode,
        double finalDemandAirVolume,
        ResolvedVentilationContext context,
        string? forcedLevelName = null)
    {
        var ventilation = configuration.Ventilation;
        var cycleTime = mode == VentilationMode.LongitudinalVentilation
            ? ventilation.Strategy.OperatingModeCycle.LongCycleTime
            : ventilation.Strategy.OperatingModeCycle.TranMiniCycleTime;

        var transitionalLevel = mode == VentilationMode.LongitudinalVentilation
            ? null
            : ResolveTransitionalLevel(ventilation.TransitionalLevels, finalDemandAirVolume, forcedLevelName);
        var longitudinalLevel = mode == VentilationMode.LongitudinalVentilation
            ? ResolveLongitudinalLevelByDemand(configuration, context, finalDemandAirVolume, forcedLevelName)
            : null;

        if (mode == VentilationMode.LongitudinalVentilation && longitudinalLevel is not null)
        {
            var longitudinalPlannedAirVolume = context.MaxAirVolumeLimit is null
                ? longitudinalLevel.LevelAirVolume
                : Math.Min(longitudinalLevel.LevelAirVolume, context.MaxAirVolumeLimit.Value);

            return new VentilationExecutionTarget
            {
                Mode = mode,
                LevelName = longitudinalLevel.LevelName,
                CycleTimeSeconds = cycleTime,
                MinimumOpenDurationSeconds = cycleTime,
                SustainAirVolume = longitudinalPlannedAirVolume,
                VariableFanFrequency = ResolveVariableFanFrequency(longitudinalLevel.VariableFanUnitList, longitudinalPlannedAirVolume, longitudinalLevel.LevelAirVolume, configuration),
                FanOpenDurationSeconds = cycleTime,
                AlternateRunCount = longitudinalLevel.VenFanUnitList.Count,
                AirInletOpeningPercent = ResolveAggregateAirInletOpening(configuration, mode, longitudinalLevel.LevelName, 100),
                AirInletTargets = ResolveAirInletTargets(configuration, mode, longitudinalLevel.LevelName, 100),
                PlannedAirVolume = longitudinalPlannedAirVolume,
                LongitudinalLevel = longitudinalLevel
            };
        }

        var selectedLevel = transitionalLevel ?? ventilation.TransitionalLevels.OrderBy(level => level.Sort).FirstOrDefault();
        var minAirVolume = selectedLevel?.AirVolume.Count > 0 ? selectedLevel.AirVolume.Min() : 0;
        var maxAirVolume = selectedLevel?.AirVolume.Count > 0 ? selectedLevel.AirVolume.Max() : Math.Max(finalDemandAirVolume, minAirVolume);
        var plannedAirVolume = Math.Clamp(finalDemandAirVolume, minAirVolume, maxAirVolume);
        var minimumOpenDuration = selectedLevel?.MinOpenDuration > 0
            ? selectedLevel.MinOpenDuration
            : configuration.Ventilation.Strategy.AirVolumeChangeLimit.FanUnitMinOpenTime;
        var minimumCloseDuration = configuration.Ventilation.Strategy.AirVolumeChangeLimit.FanUnitMinCloseTime;
        var fixedFans = selectedLevel?.FanUnitList ?? Array.Empty<FanUnitConfiguration>();
        var sustainFans = fixedFans.Where(IsSustainFan).ToList();
        var timedFans = fixedFans.Where(IsCirculateFan).ToList();
        var alternateFans = fixedFans.Where(IsAlternateFan).ToList();
        var sustainAirVolume = sustainFans.Sum(fan => Math.Max(fan.TotalAirVolume, 0));
        var remainingAirVolume = Math.Max(plannedAirVolume - sustainAirVolume, 0);
        var variableCapacity = ResolveVariableCapacity(selectedLevel);
        var variableAirVolume = Math.Min(remainingAirVolume, variableCapacity);
        remainingAirVolume = Math.Max(remainingAirVolume - variableAirVolume, 0);
        var variableFanFrequency = ResolveVariableFanFrequency(selectedLevel?.VariableFanUnitList, variableAirVolume, variableCapacity, configuration);
        var timedCapacity = timedFans.Sum(fan => Math.Max(fan.TotalAirVolume, 0));
        var maxOpenDuration = ResolveMaxOpenDuration(cycleTime, minimumOpenDuration, minimumCloseDuration);
        var timedOpenDuration = ResolveFanOpenDuration(cycleTime, minimumOpenDuration, remainingAirVolume, timedCapacity, maxOpenDuration);
        var timedAirVolume = timedCapacity <= 0 || timedOpenDuration <= 0
            ? 0
            : timedCapacity * (timedOpenDuration / (double)cycleTime);
        remainingAirVolume = Math.Max(remainingAirVolume - timedAirVolume, 0);
        var alternateAverageAirVolume = alternateFans.Count == 0
            ? 0
            : alternateFans.Average(fan => Math.Max(fan.TotalAirVolume, 0));
        var alternateMinimumRunCount = ResolveAlternateMinimumRunCount(configuration, alternateFans.Count);
        var alternateMaxRunCount = ResolveAlternateMaxRunCount(alternateFans.Count);
        var alternateOpenDuration = timedOpenDuration > 0
            ? timedOpenDuration
            : remainingAirVolume > 0
                ? Math.Min(minimumOpenDuration, maxOpenDuration)
                : 0;
        var alternateRunCount = ResolveAlternateRunCount(
            alternateMinimumRunCount,
            alternateMaxRunCount,
            alternateAverageAirVolume,
            cycleTime,
            alternateOpenDuration,
            remainingAirVolume);

        return new VentilationExecutionTarget
        {
            Mode = mode,
            LevelName = selectedLevel?.LevelName,
            CycleTimeSeconds = cycleTime,
            MinimumOpenDurationSeconds = minimumOpenDuration,
            SustainAirVolume = sustainAirVolume,
            VariableFanFrequency = variableFanFrequency,
            FanOpenDurationSeconds = Math.Max(timedOpenDuration, alternateOpenDuration),
            AlternateRunCount = alternateRunCount,
            AirInletOpeningPercent = ResolveAggregateAirInletOpening(configuration, mode, selectedLevel?.LevelName, ResolveAirInletOpening(plannedAirVolume, minAirVolume, maxAirVolume)),
            AirInletTargets = ResolveAirInletTargets(configuration, mode, selectedLevel?.LevelName, ResolveAirInletOpening(plannedAirVolume, minAirVolume, maxAirVolume)),
            PlannedAirVolume = plannedAirVolume,
            TransitionalLevel = selectedLevel
        };
    }

    public static LongitudinalVentilationLevelConfiguration? ResolveLongitudinalLevelByTemperature(
        EnvironmentControlConfiguration configuration,
        ResolvedVentilationContext context,
        double? indoorAverageTemperature)
    {
        if (indoorAverageTemperature is null || context.StartLongWindTemperature is null)
        {
            return null;
        }

        var maxAllowedLevelIndex = context.LongitudinalLevelLimitTemperature;
        var eligible = configuration.Ventilation.LongitudinalLevels
            .Where(level => maxAllowedLevelIndex is null || ExtractLevelIndex(level.LevelName) <= maxAllowedLevelIndex)
            .Where(level => indoorAverageTemperature.Value >= context.StartLongWindTemperature.Value + level.StartTempDeviation)
            .OrderBy(level => ExtractLevelIndex(level.LevelName))
            .ToList();

        return eligible.LastOrDefault()
            ?? configuration.Ventilation.LongitudinalLevels
                .Where(level => maxAllowedLevelIndex is null || ExtractLevelIndex(level.LevelName) <= maxAllowedLevelIndex)
                .OrderBy(level => Math.Abs((context.StartLongWindTemperature.Value + level.StartTempDeviation) - indoorAverageTemperature.Value))
                .ThenBy(level => ExtractLevelIndex(level.LevelName))
                .FirstOrDefault();
    }

    private static TransitionalVentilationLevelConfiguration? ResolveTransitionalLevel(
        IReadOnlyList<TransitionalVentilationLevelConfiguration> levels,
        double demandAirVolume,
        string? forcedLevelName)
    {
        if (!string.IsNullOrWhiteSpace(forcedLevelName))
        {
            return levels.FirstOrDefault(level => string.Equals(level.LevelName, forcedLevelName, StringComparison.Ordinal));
        }

        return levels
            .Where(level => level.AirVolume.Count > 0)
            .OrderBy(level =>
            {
                var min = level.AirVolume.Min();
                var max = level.AirVolume.Max();
                return demandAirVolume < min ? min - demandAirVolume :
                    demandAirVolume > max ? demandAirVolume - max : 0;
            })
            .ThenBy(level => Math.Abs(CalculateTransitionalMidpoint(level) - demandAirVolume))
            .ThenBy(level => level.Sort)
            .FirstOrDefault();
    }

    private static LongitudinalVentilationLevelConfiguration? ResolveLongitudinalLevelByDemand(
        EnvironmentControlConfiguration configuration,
        ResolvedVentilationContext context,
        double demandAirVolume,
        string? forcedLevelName)
    {
        if (!string.IsNullOrWhiteSpace(forcedLevelName))
        {
            return configuration.Ventilation.LongitudinalLevels
                .FirstOrDefault(level => string.Equals(level.LevelName, forcedLevelName, StringComparison.Ordinal));
        }

        var maxAllowedLevelIndex = context.LongitudinalLevelLimitTemperature;
        return configuration.Ventilation.LongitudinalLevels
            .Where(level => maxAllowedLevelIndex is null || ExtractLevelIndex(level.LevelName) <= maxAllowedLevelIndex)
            .OrderBy(level => Math.Abs(level.LevelAirVolume - demandAirVolume))
            .ThenBy(level => ExtractLevelIndex(level.LevelName))
            .FirstOrDefault();
    }

    private static IReadOnlyList<AirInletTarget> ResolveAirInletTargets(
        EnvironmentControlConfiguration configuration,
        VentilationMode mode,
        string? levelName,
        double fallbackOpeningPercent)
    {
        if (string.IsNullOrWhiteSpace(levelName))
        {
            return Array.Empty<AirInletTarget>();
        }

        var mapping = configuration.Ventilation.AirInlet.LevelMappings.FirstOrDefault(item =>
            string.Equals(item.LevelName, levelName, StringComparison.Ordinal)
            && (item.ParsedVentilationMode is null || item.ParsedVentilationMode == mode));

        if (mapping is null || mapping.AirInlets.Count == 0)
        {
            return Array.Empty<AirInletTarget>();
        }

        return mapping.AirInlets
            .Where(item => item.IsActive && !string.IsNullOrWhiteSpace(item.Name))
            .Select(item => new AirInletTarget
            {
                EquipmentId = item.Name!,
                OpeningPercent = item.OpeningPercentage
            })
            .ToList();
    }

    private static double ResolveAggregateAirInletOpening(
        EnvironmentControlConfiguration configuration,
        VentilationMode mode,
        string? levelName,
        double fallbackOpeningPercent)
    {
        var targets = ResolveAirInletTargets(configuration, mode, levelName, fallbackOpeningPercent);
        return targets.Count == 0 ? fallbackOpeningPercent : targets.Average(target => target.OpeningPercent);
    }

    private static int ResolveVariableFanFrequency(
        IReadOnlyList<VariableFanUnitConfiguration>? variableFans,
        double demandedAirVolume,
        double availableAirVolume,
        EnvironmentControlConfiguration configuration)
    {
        if (variableFans is null || variableFans.Count == 0 || demandedAirVolume <= 0 || availableAirVolume <= 0)
        {
            return 0;
        }

        var modelSettings = configuration.Ventilation.VariableFanSettings
            .Where(setting => variableFans.Any(fan => string.Equals(fan.ModelName, setting.ModelName, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var minFrequency = modelSettings.Count == 0 ? 0 : modelSettings.Min(setting => setting.MinOpenFrequency);
        var maxFrequency = modelSettings.Count == 0
            ? variableFans.Max(item => item.OpenFrequency)
            : modelSettings.Max(setting => setting.MaxOpenFrequency);

        if (maxFrequency <= 0)
        {
            return 0;
        }

        var ratio = Math.Clamp(demandedAirVolume / availableAirVolume, 0, 1);
        var frequency = minFrequency + ((maxFrequency - minFrequency) * ratio);
        return (int)Math.Round(frequency, MidpointRounding.AwayFromZero);
    }

    private static double ResolveVariableCapacity(TransitionalVentilationLevelConfiguration? level)
    {
        if (level is null || level.VariableFanUnitList.Count == 0 || level.AirVolume.Count == 0)
        {
            return 0;
        }

        var fixedCapacity = level.FanUnitList.Sum(fan => Math.Max(fan.TotalAirVolume, 0));
        var maxLevelCapacity = level.AirVolume.Max();
        return Math.Max(maxLevelCapacity - fixedCapacity, 0);
    }

    private static int ResolveFanOpenDuration(
        int cycleTimeSeconds,
        int minimumOpenDurationSeconds,
        double demandedAirVolume,
        double availableAirVolume,
        int maximumOpenDurationSeconds)
    {
        if (cycleTimeSeconds <= 0 || demandedAirVolume <= 0 || availableAirVolume <= 0 || maximumOpenDurationSeconds <= 0)
        {
            return 0;
        }

        var targetDuration = (int)Math.Round(cycleTimeSeconds * Math.Clamp(demandedAirVolume / availableAirVolume, 0, 1), MidpointRounding.AwayFromZero);
        var lowerBound = Math.Min(minimumOpenDurationSeconds, maximumOpenDurationSeconds);
        return Math.Min(maximumOpenDurationSeconds, Math.Max(lowerBound, targetDuration));
    }

    private static int ResolveAlternateRunCount(
        int minimumRunCount,
        int maximumRunCount,
        double averageFanAirVolume,
        int cycleTimeSeconds,
        int fanOpenDurationSeconds,
        double remainingAirVolume)
    {
        if (minimumRunCount <= 0 || maximumRunCount <= 0 || averageFanAirVolume <= 0 || cycleTimeSeconds <= 0 || fanOpenDurationSeconds <= 0 || remainingAirVolume <= 0)
        {
            return 0;
        }

        var perFanContribution = averageFanAirVolume * (fanOpenDurationSeconds / (double)cycleTimeSeconds);
        if (perFanContribution <= 0)
        {
            return 0;
        }

        var requestedCount = (int)Math.Ceiling(remainingAirVolume / perFanContribution);
        return Math.Min(Math.Max(requestedCount, minimumRunCount), maximumRunCount);
    }

    private static int ResolveMaxOpenDuration(int cycleTimeSeconds, int minimumOpenDurationSeconds, int minimumCloseDurationSeconds)
    {
        if (cycleTimeSeconds <= 0)
        {
            return 0;
        }

        var cappedByCloseTime = Math.Max(cycleTimeSeconds - Math.Max(minimumCloseDurationSeconds, 0), 0);
        if (cappedByCloseTime <= 0)
        {
            return Math.Min(cycleTimeSeconds, Math.Max(minimumOpenDurationSeconds, 0));
        }

        return cappedByCloseTime;
    }

    private static int ResolveAlternateMinimumRunCount(EnvironmentControlConfiguration configuration, int alternateFanCount)
    {
        if (alternateFanCount <= 0)
        {
            return 0;
        }

        var configured = Math.Max(configuration.Ventilation.Strategy.TransitionalVentilation.AlternateRunNum, 0);
        if (alternateFanCount == 1)
        {
            return 1;
        }

        return Math.Min(Math.Max(configured, 1), alternateFanCount - 1);
    }

    private static int ResolveAlternateMaxRunCount(int alternateFanCount) =>
        alternateFanCount <= 0 ? 0 : alternateFanCount == 1 ? 1 : alternateFanCount - 1;

    private static double ResolveAirInletOpening(double plannedAirVolume, double minAirVolume, double maxAirVolume)
    {
        if (maxAirVolume <= minAirVolume)
        {
            return plannedAirVolume > 0 ? 100 : 0;
        }

        var ratio = Math.Clamp((plannedAirVolume - minAirVolume) / (maxAirVolume - minAirVolume), 0, 1);
        return Math.Round(ratio * 100, 2);
    }

    internal static string? GetFirstTransitionalLevel(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.TransitionalLevels.OrderBy(item => item.Sort).FirstOrDefault()?.LevelName;

    private static int ExtractLevelIndex(string? levelName)
    {
        if (string.IsNullOrWhiteSpace(levelName))
        {
            return 0;
        }

        var digits = new string(levelName.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var value) ? value : 0;
    }

    private static double CalculateTransitionalMidpoint(TransitionalVentilationLevelConfiguration level) =>
        level.AirVolume.Count == 0 ? 0 : (level.AirVolume.Min() + level.AirVolume.Max()) / 2.0;

    private static bool IsSustainFan(FanUnitConfiguration fan) => fan.OperationMode == FanOperationMode.Sustain;

    private static bool IsCirculateFan(FanUnitConfiguration fan) => fan.OperationMode == FanOperationMode.Circulate;

    private static bool IsAlternateFan(FanUnitConfiguration fan) => fan.OperationMode == FanOperationMode.Alternately;
}

internal static class StateMachineReasonBuilder
{
    public static string Build(StateMachineDecisionContext context, StateMachineEvaluation evaluation)
    {
        var baseReason = context.DesiredMode switch
        {
            VentilationMode.LongitudinalVentilation => $"满足纵向进入条件，室内温度 {Format(context.Snapshot.IndoorAvgTemp)}，纵向启动温度 {Format(context.Context.StartLongWindTemperature)}",
            VentilationMode.MiniVentilation => $"室内温度 {Format(context.Snapshot.IndoorAvgTemp)} 落在目标/舒适区间内",
            _ => $"室内温度 {Format(context.Snapshot.IndoorAvgTemp)} 高于舒适温度 {Format(context.Context.ComfortTemperature)}，进入过渡通风"
        };

        if (context.FinalMode != context.DesiredMode || !string.Equals(context.FinalLevel, context.RequestedExecutionTarget?.LevelName, StringComparison.Ordinal))
        {
            baseReason += $"；当前按状态机规则执行 {context.FinalMode} {context.FinalLevel ?? "-"}";
        }

        if (context.TriggeredRules.Count > 0)
        {
            baseReason += $"；规则 {string.Join(", ", context.TriggeredRules.Distinct())}";
        }

        if (!string.IsNullOrWhiteSpace(evaluation.Explanation))
        {
            baseReason += $"；状态机={evaluation.NodeName}/{evaluation.TransitionKind}；{evaluation.Explanation}";
        }

        return baseReason;
    }

    private static string Format(double? value) => value?.ToString("0.###") ?? "null";
}
