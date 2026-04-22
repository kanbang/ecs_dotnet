using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

using Awing.EnvironmentControl.Domain.Decisions.Shared;

namespace Awing.EnvironmentControl.Domain.Decisions.StateMachine;
/// <summary>
/// 状态机版“期望模式”解析器。
/// 它只回答业务上此刻应该趋向哪个模式，不负责处理渐进切换与执行层约束。
/// </summary>
internal sealed class StateMachineDesiredModeResolver
{
    /// <summary>
    /// 根据当前快照和已解析上下文判断“业务上希望趋向的模式”。
    /// 这里只回答目标模式，不处理延时、渐进切换或执行层是否允许立即到位。
    /// </summary>
    public VentilationMode Resolve(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context,
        ICollection<string> triggeredRules)
    {
        var strategy = configuration.Ventilation.Strategy.LongitudinalVentilation;
        var firstLongitudinalLevel = configuration.Ventilation.LongitudinalLevels
            .OrderBy(item => VentilationLevelResolver.ExtractLevelIndex(item.LevelName))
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
}
/// <summary>
/// 状态机版风量链路。
/// 串起基础风量、气体/除湿修正和变化率约束，输出真正参与闭环的需求风量。
/// </summary>
internal sealed class StateMachineAirVolumePipeline
{
    /// <summary>
    /// 执行完整风量链路计算。
    /// 顺序为：基础目标风量 -> 气体/除湿修正 -> 变化率与延时约束，输出真正参与闭环的需求风量。
    /// </summary>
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

    /// <summary>
    /// 按目标模式选择对应的基础风量求解路径。
    /// 同时在最小通风路径下输出趋势跟踪结果，供后续状态延续使用。
    /// </summary>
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

    /// <summary>
    /// 计算最小通风模式下的基础风量。
    /// 先尝试按温差变化比例调节；若变化不足以触发比例调整，则退回到趋势累积逻辑。
    /// </summary>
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

    /// <summary>
    /// 按舒适温度到纵向启动温度之间的区间比例，插值得到过渡通风目标风量。
    /// </summary>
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

    /// <summary>
    /// 根据舍内温度命中纵向档位，再取该档位的目标风量。
    /// 若存在总风量上限，则在这里做最终裁剪。
    /// </summary>
    private static double ResolveLongitudinalAirVolume(
        EnvironmentControlConfiguration configuration,
        ResolvedVentilationContext context,
        EnvironmentControlSnapshot snapshot)
    {
        var selectedLevel = VentilationLevelResolver.ResolveLongitudinalLevelByTemperature(configuration, context, snapshot.IndoorAvgTemp);
        if (selectedLevel is null)
        {
            return 0;
        }

        return context.MaxAirVolumeLimit is null
            ? selectedLevel.LevelAirVolume
            : Math.Min(selectedLevel.LevelAirVolume, context.MaxAirVolumeLimit.Value);
    }

    /// <summary>
    /// 在基础风量上依次尝试气体修正和除湿修正。
    /// 气体修正优先级更高，只要命中气体规则就不再继续评估除湿加风。
    /// </summary>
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

    /// <summary>
    /// 根据 CO2 / NH3 规则对基础风量做增减修正。
    /// 返回 null 表示本轮没有命中任何气体修正规则。
    /// </summary>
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

    /// <summary>
    /// 根据湿度偏差和除湿配置决定是否额外加风。
    /// 若命中停止条件、时间窗或日龄窗，则直接返回 null。
    /// </summary>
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

    /// <summary>
    /// 对修正后的风量施加升级/降级延时和最大变化率约束。
    /// 这是从“理论需求风量”收敛到“这一拍允许实际采用的风量”的最后一道闸门。
    /// </summary>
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

        var isMiniVentilation = desiredMode == VentilationMode.MiniVentilation;
        var autoAdjust = isMiniVentilation
            ? configuration.Ventilation.Strategy.MiniVentilation.AutoAdjust
            : configuration.Ventilation.Strategy.TransitionalVentilation.AutoAdjust;
        var configuredMinVariation = isMiniVentilation
            ? configuration.Ventilation.Strategy.MiniVentilation.MinVariation
            : configuration.Ventilation.Strategy.TransitionalVentilation.MinVariation;
        var configuredMaxVariation = isMiniVentilation
            ? configuration.Ventilation.Strategy.MiniVentilation.MaxVariation
            : configuration.Ventilation.Strategy.TransitionalVentilation.MaxVariation;
        var minVariation = (autoAdjust ? 1 : configuredMinVariation) / 100.0;
        var maxVariation = (autoAdjust ? (isMiniVentilation ? 15 : 25) : configuredMaxVariation) / 100.0;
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

    /// <summary>
    /// 更新最小通风模式下的温度趋势缓存。
    /// 仅保留同方向的最近三个样本，用于判断是否需要在微小温差下也做一步最小调节。
    /// </summary>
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
/// <summary>
/// 状态机版模式/档位收敛器。
/// 用来解决“期望去哪里”和“这一拍允许实际落在哪里”之间的差异。
/// </summary>
internal sealed class StateMachineSelectionResolver
{
    private readonly IncrementalModeTransitionRule _stepRule;

    /// <summary>
    /// 创建一个模式/档位收敛器。
    /// stepRule 用于在跨模式切换时给出“按渐进规则下一步应走向哪里”。
    /// </summary>
    public StateMachineSelectionResolver(IncrementalModeTransitionRule stepRule)
    {
        _stepRule = stepRule;
    }

    /// <summary>
    /// 根据期望模式、当前运行状态和请求执行目标，决定这一拍最终允许落到的模式/档位。
    /// 同模式时走档位收敛逻辑，跨模式时走渐进切换逻辑。
    /// </summary>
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
                    VentilationLevelResolver.GetFirstTransitionalLevel(configuration),
                    VentilationLevelResolver.GetFirstTransitionalLevel(configuration),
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

    /// <summary>
    /// 处理最小/过渡模式下的同模式档位收敛。
    /// 通过延时和趋势样本控制升降档节奏，避免请求档位直接跳变到位。
    /// </summary>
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

        var direction = VentilationLevelResolver.CompareLevel(requestedLevel, currentState.CurrentLevel);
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
        var nextLevel = VentilationLevelResolver.ResolveAdjacentTransitionalLevel(configuration, currentState.CurrentLevel, requestedLevel);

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

    /// <summary>
    /// 处理纵向模式下的同模式档位收敛。
    /// 与过渡模式不同，这里利用舍温样本均值重新解释目标档位，避免瞬时温度噪声导致抖动。
    /// </summary>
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

        var direction = VentilationLevelResolver.CompareLevel(requestedLevel, currentState.CurrentLevel);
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
        var resolvedRequestedLevel = VentilationLevelResolver.ResolveLongitudinalLevelByTemperature(configuration, context, averagedIndoorTemp)?.LevelName
            ?? requestedLevel;
        var nextLevel = VentilationLevelResolver.ResolveAdjacentLongitudinalLevel(configuration, currentState.CurrentLevel, resolvedRequestedLevel);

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

    /// <summary>
    /// 处理跨模式切换。
    /// 先依据升级/降级延时判断是否允许动作，再通过逐步逼近规则决定这一拍的下一步模式/档位。
    /// </summary>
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

    /// <summary>
    /// 统一创建一份收敛结果对象。
    /// 这个工厂方法把构造参数顺序固定下来，避免各条分支手工 new 时漏字段。
    /// </summary>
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

    /// <summary>
    /// 更新档位调整趋势缓存。
    /// 同方向的样本会持续累积，方向改变时会从当前样本重新起算。
    /// </summary>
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

    /// <summary>
    /// 计算去极值平均值。
    /// 样本数至少为 3 时会去掉一个最小值和一个最大值，降低尖峰噪声影响。
    /// </summary>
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

    /// <summary>
    /// 为模式定义一个从低到高的顺序等级。
    /// 用于判断跨模式切换属于“升级”还是“降级”，从而选择不同的延时时间。
    /// </summary>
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
/// <summary>
/// 状态机版执行目标映射器。
/// 把最终模式/档位与需求风量落成频率、风窗开度、交替数量等设备侧参数。
/// </summary>
internal sealed class StateMachineExecutionTargetResolver
{
    /// <summary>
    /// 把最终模式、档位和需求风量映射成一份可执行目标。
    /// 输出包含周期时长、风窗、变频频率、固定风机开机时长和交替台数等设备侧参数。
    /// </summary>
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
            : VentilationLevelResolver.ResolveTransitionalLevel(ventilation.TransitionalLevels, finalDemandAirVolume, forcedLevelName);
        var longitudinalLevel = mode == VentilationMode.LongitudinalVentilation
            ? VentilationLevelResolver.ResolveLongitudinalLevelByDemand(configuration, context, finalDemandAirVolume, forcedLevelName)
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

    /// <summary>
    /// 根据模式和档位解析风窗目标列表。
    /// 如果配置中没有显式映射，则返回空列表，后续由聚合开度回退逻辑兜底。
    /// </summary>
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

    /// <summary>
    /// 计算风窗整体开度。
    /// 若有显式风窗目标，则取平均值；否则退回调用方提供的开度估算值。
    /// </summary>
    private static double ResolveAggregateAirInletOpening(
        EnvironmentControlConfiguration configuration,
        VentilationMode mode,
        string? levelName,
        double fallbackOpeningPercent)
    {
        var targets = ResolveAirInletTargets(configuration, mode, levelName, fallbackOpeningPercent);
        return targets.Count == 0 ? fallbackOpeningPercent : targets.Average(target => target.OpeningPercent);
    }

    /// <summary>
    /// 将变频风机承担的目标风量折算成频率。
    /// 频率会在模型允许的最小/最大频率之间按容量比例线性插值。
    /// </summary>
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

    /// <summary>
    /// 估算过渡档位下变频风机可承担的最大风量。
    /// 这里把“档位最大风量 - 固定风机总能力”视为变频部分的理论容量。
    /// </summary>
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

    /// <summary>
    /// 根据目标风量占固定风机可用能力的比例，折算出本周期固定风机开机时长。
    /// 结果会同时受最小开机时长和最大允许开机时长约束。
    /// </summary>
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

    /// <summary>
    /// 根据剩余风量需求估算本周期应投入的交替风机台数。
    /// 结果会被限制在最小/最大允许台数之间。
    /// </summary>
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

    /// <summary>
    /// 计算周期内固定风机允许的最大开机时长。
    /// 该值需要同时满足周期总长和最小关机时长要求。
    /// </summary>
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

    /// <summary>
    /// 解析交替风机的最小投运台数。
    /// 一方面受配置值影响，另一方面不能超过“交替风机总数减一”的自然上限。
    /// </summary>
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

    /// <summary>
    /// 解析交替风机允许投入的最大台数。
    /// 约束为：若存在多台交替风机，最多保留一台不参与交替。
    /// </summary>
    private static int ResolveAlternateMaxRunCount(int alternateFanCount) =>
        alternateFanCount <= 0 ? 0 : alternateFanCount == 1 ? 1 : alternateFanCount - 1;

    /// <summary>
    /// 将规划风量在线性区间内折算为风窗开度百分比。
    /// 当区间无效时，退化为“有风量即全开、无风量即关闭”。
    /// </summary>
    private static double ResolveAirInletOpening(double plannedAirVolume, double minAirVolume, double maxAirVolume)
    {
        if (maxAirVolume <= minAirVolume)
        {
            return plannedAirVolume > 0 ? 100 : 0;
        }

        var ratio = Math.Clamp((plannedAirVolume - minAirVolume) / (maxAirVolume - minAirVolume), 0, 1);
        return Math.Round(ratio * 100, 2);
    }

    /// <summary>
    /// 计算过渡档位风量区间的中点。
    /// 主要用于变频频率和开度类推导中的参考值。
    /// </summary>
    private static double CalculateTransitionalMidpoint(TransitionalVentilationLevelConfiguration level) =>
        level.AirVolume.Count == 0 ? 0 : (level.AirVolume.Min() + level.AirVolume.Max()) / 2.0;

    /// <summary>
    /// 判断某台固定风机是否属于常开区。
    /// </summary>
    private static bool IsSustainFan(FanUnitConfiguration fan) => fan.OperationMode == FanOperationMode.Sustain;

    /// <summary>
    /// 判断某台固定风机是否属于循环区。
    /// </summary>
    private static bool IsCirculateFan(FanUnitConfiguration fan) => fan.OperationMode == FanOperationMode.Circulate;

    /// <summary>
    /// 判断某台固定风机是否属于交替区。
    /// </summary>
    private static bool IsAlternateFan(FanUnitConfiguration fan) => fan.OperationMode == FanOperationMode.Alternately;
}
/// <summary>
/// 状态机版原因文本构建器。
/// 统一组织对外展示的 reason 文本，避免决策链路各处手工拼接描述。
/// </summary>
internal static class StateMachineReasonBuilder
{
    /// <summary>
    /// 把状态机上下文和解释结果整理成最终的 reason 文本。
    /// 文本会同时包含目标模式判断依据、实际落地结果、触发规则和状态机节点解释。
    /// </summary>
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

    /// <summary>
    /// 统一格式化可空数值，方便 reason 文本在缺少传感器值时仍保持可读。
    /// </summary>
    private static string Format(double? value) => value?.ToString("0.###") ?? "null";
}
