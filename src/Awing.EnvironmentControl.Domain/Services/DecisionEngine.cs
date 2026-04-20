using Awing.EnvironmentControl.Domain.Models;

namespace Awing.EnvironmentControl.Domain.Services;

/// <summary>
/// 负责把“当前环境上下文 + 历史控制记忆”翻译成一次可执行的通风决策。
/// 审阅时可以把 Decide() 看成 5 个阶段：
/// 模式选择 -> 基础风量 -> 修正风量 -> 变化约束 -> 档位/执行目标收敛。
/// </summary>
public sealed class DecisionEngine
{
    /// <summary>
    /// 决策主流程。
    /// 建议把它看成“理论目标生成”与“执行收敛”两段：
    /// 前半段负责算出理论模式/风量，后半段负责把理论目标收敛成当前这一拍真正可执行的模式、档位与设备参数。
    /// </summary>
    public VentilationDecision Decide(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context)
    {
        var triggeredRules = new List<string>();

        // desiredMode 是“理想模式”，还没考虑跨模式切换、档位冻结等执行层约束。
        var desiredMode = ResolveDesiredMode(configuration, snapshot, currentState, context, triggeredRules);
        // requestedBaseAirVolume 是模式内按业务曲线算出来的基础目标风量。
        var requestedBaseAirVolume = ResolveRequestedBaseAirVolume(configuration, snapshot, currentState, context, desiredMode, out var miniTrend);
        // correctedAirVolume 叠加气体/除湿等修正，但仍未应用变化率约束。
        var correctedAirVolume = ResolveCorrectedAirVolume(configuration, snapshot, context, desiredMode, requestedBaseAirVolume, triggeredRules);
        // actualDemandAirVolume 才是本轮真正参与控制闭环的需求风量。
        var actualDemandAirVolume = ApplyAirVolumeChangeConstraint(configuration, snapshot, currentState, correctedAirVolume, desiredMode);
        var requestedTarget = ResolveExecutionTarget(configuration, desiredMode, actualDemandAirVolume, context);

        // selection 负责处理中间最容易混淆的一层：
        // “想去哪个模式/档位”和“当前这一拍允许实际落在哪个模式/档位”不一定相同。
        var selection = ResolveSelection(
            configuration,
            snapshot,
            currentState,
            context,
            desiredMode,
            actualDemandAirVolume,
            requestedTarget);

        var executionTarget = ResolveExecutionTarget(
            configuration,
            selection.Mode,
            selection.EffectiveDemandAirVolume,
            context,
            selection.LevelName);

        var executionPhase = ResolveExecutionPhase(currentState, executionTarget.Mode, executionTarget.LevelName, selection.EffectiveDemandAirVolume);

        return new VentilationDecision
        {
            Mode = executionTarget.Mode,
            DesiredMode = desiredMode,
            BaseAirVolume = requestedBaseAirVolume,
            CorrectedAirVolume = correctedAirVolume,
            FinalDemandAirVolume = selection.EffectiveDemandAirVolume,
            TargetLevel = executionTarget.LevelName,
            RequestedLevel = requestedTarget.LevelName,
            ExecutionPhase = executionPhase,
            Reason = BuildReason(executionTarget.Mode, desiredMode, triggeredRules, snapshot, context, selection),
            TriggeredRules = triggeredRules,
            MiniTrend = selection.MiniTrend ?? miniTrend,
            TranMiniAdjustmentTrend = selection.TranMiniAdjustmentTrend,
            LongitudinalAdjustmentTrend = selection.LongitudinalAdjustmentTrend,
            CrossModeTransition = selection.CrossModeTransition,
            ExecutionTarget = executionTarget
        };
    }

    /// <summary>
    /// 这里只判断“按环境条件本轮应该处于哪种通风模式”。
    /// 真正是否立即切到该模式，要在 ResolveSelection 阶段再结合历史状态判断。
    /// </summary>
    private static VentilationMode ResolveDesiredMode(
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

    /// <summary>
    /// 模式内基础风量入口。
    /// 这里只根据当前 desiredMode 选择对应的模式公式，不处理气体、除湿、延时或逐档约束。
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
    /// 最小通风风量不是每次都直接回到基础值：
    /// 若存在上一轮需求风量与温度样本，会按变化趋势和变化比例渐进调整。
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
    /// 过渡通风基础风量。
    /// 室温处于舒适温度与纵向启动温度之间时，按线性插值在过渡最小/最大风量之间取值。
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
    /// 纵向通风基础风量。
    /// 本质上是“先按温度选纵向档位，再取该档位风量”。
    /// </summary>
    private static double ResolveLongitudinalAirVolume(
        EnvironmentControlConfiguration configuration,
        ResolvedVentilationContext context,
        EnvironmentControlSnapshot snapshot)
    {
        var selectedLevel = ResolveLongitudinalLevel(configuration, context, snapshot);
        if (selectedLevel is null)
        {
            return 0;
        }

        return context.MaxAirVolumeLimit is null
            ? selectedLevel.LevelAirVolume
            : Math.Min(selectedLevel.LevelAirVolume, context.MaxAirVolumeLimit.Value);
    }

    /// <summary>
    /// 业务修正链入口。
    /// 当前策略是“先检查气体修正，再检查除湿修正，否则回退基础风量”，不是把多种修正简单叠加。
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
    /// 气体修正。
    /// 返回 null 表示本轮未命中任何气体规则，调用方应继续后续修正链；
    /// 返回数值则表示气体规则已经决定了本轮修正后的目标风量。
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
    /// 除湿修正。
    /// 需要同时满足：业务开关开启、日龄与时间窗命中、湿帘/加热互斥条件未触发、湿度超阈。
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
    /// 风量变化约束。
    /// 用来把“理论上想要的风量”收敛成“当前这一拍允许变化到的风量”，避免跳变。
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

    /// <summary>
    /// 执行收敛层。
    /// 这里解决的是“当前这一拍实际允许落在哪个模式/档位”，
    /// 因此它可能与 desiredMode/requestedTarget 不一致。
    /// </summary>
    private static SelectionResult ResolveSelection(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context,
        VentilationMode desiredMode,
        double actualDemandAirVolume,
        VentilationExecutionTarget requestedTarget)
    {
        if (currentState.CurrentMode is null)
        {
            return desiredMode == VentilationMode.LongitudinalVentilation
                ? CreateSelection(
                    VentilationMode.TransitionalVentilation,
                    GetFirstTransitionalLevel(configuration),
                    actualDemandAirVolume,
                    currentState.MiniTrend,
                    null,
                    null,
                    null)
                : CreateSelection(
                    desiredMode,
                    requestedTarget.LevelName,
                    actualDemandAirVolume,
                    currentState.MiniTrend,
                    null,
                    null,
                    null);
        }

        if (currentState.CurrentMode == desiredMode)
        {
            return desiredMode == VentilationMode.LongitudinalVentilation
                ? ResolveSameModeLongitudinalSelection(configuration, snapshot, currentState, context, actualDemandAirVolume, requestedTarget.LevelName)
                : ResolveSameModeTranMiniSelection(configuration, snapshot, currentState, actualDemandAirVolume, requestedTarget.LevelName);
        }

        return ResolveCrossModeSelection(configuration, snapshot, currentState, desiredMode, actualDemandAirVolume);
    }

    /// <summary>
    /// 同模式下的最小/过渡收敛。
    /// 重点处理同模式内延时、趋势样本和逐档逼近，而不是直接一步跳到请求档位。
    /// </summary>
    private static SelectionResult ResolveSameModeTranMiniSelection(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        double requestedAirVolume,
        string? requestedLevel)
    {
        if (string.IsNullOrWhiteSpace(requestedLevel)
            || string.IsNullOrWhiteSpace(currentState.CurrentLevel)
            || string.Equals(requestedLevel, currentState.CurrentLevel, StringComparison.Ordinal))
        {
            return CreateSelection(
                currentState.CurrentMode ?? VentilationMode.TransitionalVentilation,
                requestedLevel ?? currentState.CurrentLevel,
                requestedAirVolume,
                currentState.MiniTrend,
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
                currentState.PreviousFinalDemandAirVolume ?? requestedAirVolume,
                currentState.MiniTrend,
                trend,
                null,
                null);
        }

        var averagedDemand = trend is null || trend.Samples.Count == 0
            ? requestedAirVolume
            : AverageWithoutExtremes(trend.Samples);
        var nextLevel = ResolveAdjacentTransitionalLevel(
            configuration,
            currentState.CurrentLevel,
            requestedLevel);

        return CreateSelection(
            currentState.CurrentMode ?? VentilationMode.TransitionalVentilation,
            nextLevel,
            averagedDemand,
            currentState.MiniTrend,
            null,
            null,
            null);
    }

    /// <summary>
    /// 同模式下的纵向收敛。
    /// 与最小/过渡类似，但纵向更偏向温差驱动的逐档调节。
    /// </summary>
    private static SelectionResult ResolveSameModeLongitudinalSelection(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context,
        double requestedAirVolume,
        string? requestedLevel)
    {
        if (string.IsNullOrWhiteSpace(requestedLevel)
            || string.IsNullOrWhiteSpace(currentState.CurrentLevel)
            || string.Equals(requestedLevel, currentState.CurrentLevel, StringComparison.Ordinal)
            || snapshot.IndoorAvgTemp is null)
        {
            return CreateSelection(
                VentilationMode.LongitudinalVentilation,
                requestedLevel ?? currentState.CurrentLevel,
                requestedAirVolume,
                currentState.MiniTrend,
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
                currentState.PreviousFinalDemandAirVolume ?? requestedAirVolume,
                currentState.MiniTrend,
                null,
                trend,
                null);
        }

        var averagedIndoorTemp = trend is null || trend.Samples.Count == 0
            ? snapshot.IndoorAvgTemp.Value
            : AverageWithoutExtremes(trend.Samples);
        var resolvedRequestedLevel = ResolveLongitudinalLevel(configuration, context, averagedIndoorTemp)?.LevelName ?? requestedLevel;
        var nextLevel = ResolveAdjacentLongitudinalLevel(
            configuration,
            currentState.CurrentLevel,
            resolvedRequestedLevel);

        return CreateSelection(
            VentilationMode.LongitudinalVentilation,
            nextLevel,
            requestedAirVolume,
            currentState.MiniTrend,
            null,
            null,
            null);
    }

    /// <summary>
    /// 跨模式收敛。
    /// 模式切换不允许直接跳到最终目标，而是通过 StepTowardDesiredMode 逐步推进。
    /// </summary>
    private static SelectionResult ResolveCrossModeSelection(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        VentilationMode desiredMode,
        double requestedAirVolume)
    {
        if (currentState.CurrentMode is null)
        {
            return CreateSelection(desiredMode, null, requestedAirVolume, currentState.MiniTrend, null, null, null);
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
                currentState.PreviousFinalDemandAirVolume ?? requestedAirVolume,
                currentState.MiniTrend,
                null,
                null,
                tracker);
        }

        var (mode, level) = StepTowardDesiredMode(configuration, currentMode, currentState.CurrentLevel, desiredMode);
        return CreateSelection(mode, level, requestedAirVolume, currentState.MiniTrend, null, null, null);
    }

    /// <summary>
    /// 设备层执行目标求解。
    /// 输入是已经收敛后的模式/档位/需求风量，输出是周期时长、风窗开度、变频频率、交替数量等可直接规划的参数。
    /// </summary>
    private static VentilationExecutionTarget ResolveExecutionTarget(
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

    /// <summary>
    /// 风窗目标拆分。
    /// 若档位映射里定义了具体风窗清单，则按清单展开；否则调用方使用聚合开度兜底。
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

    private static double ResolveAggregateAirInletOpening(
        EnvironmentControlConfiguration configuration,
        VentilationMode mode,
        string? levelName,
        double fallbackOpeningPercent)
    {
        var targets = ResolveAirInletTargets(configuration, mode, levelName, fallbackOpeningPercent);
        if (targets.Count == 0)
        {
            return fallbackOpeningPercent;
        }

        return targets.Average(item => item.OpeningPercent);
    }

    /// <summary>
    /// 过渡档位选择。
    /// forcedLevelName 用于“执行层已经决定当前必须落在某档”的场景，否则按目标风量寻找最接近档位。
    /// </summary>
    private static TransitionalVentilationLevelConfiguration? ResolveTransitionalLevel(
        IReadOnlyList<TransitionalVentilationLevelConfiguration> levels,
        double targetAirVolume,
        string? forcedLevelName = null)
    {
        if (!string.IsNullOrWhiteSpace(forcedLevelName))
        {
            var forced = levels.FirstOrDefault(level => string.Equals(level.LevelName, forcedLevelName, StringComparison.Ordinal));
            if (forced is not null)
            {
                return forced;
            }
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
            .FirstOrDefault();
    }

    /// <summary>
    /// 按当前温度选择纵向档位。
    /// 这是理论层的档位求解，主要用于判断纵向基础风量。
    /// </summary>
    private static LongitudinalVentilationLevelConfiguration? ResolveLongitudinalLevel(
        EnvironmentControlConfiguration configuration,
        ResolvedVentilationContext context,
        EnvironmentControlSnapshot snapshot)
    {
        if (snapshot.IndoorAvgTemp is null || context.StartLongWindTemperature is null)
        {
            return null;
        }

        return ResolveLongitudinalLevel(configuration, context, snapshot.IndoorAvgTemp.Value);
    }

    private static LongitudinalVentilationLevelConfiguration? ResolveLongitudinalLevel(
        EnvironmentControlConfiguration configuration,
        ResolvedVentilationContext context,
        double indoorAverageTemperature)
    {
        if (context.StartLongWindTemperature is null)
        {
            return null;
        }

        var maxAllowedLevelIndex = context.LongitudinalLevelLimitTemperature;
        var eligible = configuration.Ventilation.LongitudinalLevels
            .Where(level => maxAllowedLevelIndex is null || ExtractLevelIndex(level.LevelName) <= maxAllowedLevelIndex)
            .Where(level => indoorAverageTemperature >= context.StartLongWindTemperature.Value + level.StartTempDeviation)
            .OrderBy(level => ExtractLevelIndex(level.LevelName))
            .ToList();

        return eligible.LastOrDefault()
            ?? configuration.Ventilation.LongitudinalLevels
                .Where(level => maxAllowedLevelIndex is null || ExtractLevelIndex(level.LevelName) <= maxAllowedLevelIndex)
                .OrderBy(level => Math.Abs((context.StartLongWindTemperature.Value + level.StartTempDeviation) - indoorAverageTemperature))
                .ThenBy(level => ExtractLevelIndex(level.LevelName))
                .FirstOrDefault();
    }

    /// <summary>
    /// 按需求风量反查纵向档位。
    /// 这是执行层的档位求解，主要用于把已收敛的风量落到具体纵向档位。
    /// </summary>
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

    /// <summary>
    /// 变频频率估算。
    /// 当前实现按目标风量 / 可用风量做比例映射，再夹在配置允许频率区间内。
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
    /// 固定风机在一个周期内的开启时长。
    /// 会同时受最小开启时长与最小关闭时长折算出的最大开启时长限制。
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
    /// 交替风机运行台数求解。
    /// 基于单台在本周期内的等效贡献风量，反推还需要多少台交替风机。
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

    /// <summary>
    /// 执行阶段判定。
    /// 这里只表达当前相对上一拍是在升风、降风、持平还是刚切换稳定，不参与控制闭环。
    /// </summary>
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

    /// <summary>
    /// 生成人类可读的决策说明。
    /// 会把理论目标与最终执行结果之间的差异也写出来，方便审阅“为什么没有一步到位”。
    /// </summary>
    private static string BuildReason(
        VentilationMode mode,
        VentilationMode desiredMode,
        IReadOnlyCollection<string> triggeredRules,
        EnvironmentControlSnapshot snapshot,
        ResolvedVentilationContext context,
        SelectionResult selection)
    {
        var baseReason = desiredMode switch
        {
            VentilationMode.LongitudinalVentilation => $"满足纵向进入条件，室内温度 {Format(snapshot.IndoorAvgTemp)}，纵向启动温度 {Format(context.StartLongWindTemperature)}",
            VentilationMode.MiniVentilation => $"室内温度 {Format(snapshot.IndoorAvgTemp)} 落在目标/舒适区间内",
            _ => $"室内温度 {Format(snapshot.IndoorAvgTemp)} 高于舒适温度 {Format(context.ComfortTemperature)}，进入过渡通风"
        };

        if (mode != desiredMode || !string.Equals(selection.LevelName, selection.RequestedLevelName, StringComparison.Ordinal))
        {
            baseReason += $"；当前按延时/逐档规则执行 {mode} {selection.LevelName ?? "-"}";
        }

        if (triggeredRules.Count > 0)
        {
            baseReason += $"；规则 {string.Join(", ", triggeredRules.Distinct())}";
        }

        return baseReason;
    }

    /// <summary>
    /// 构造收敛结果的便捷方法。
    /// RequestedLevelName 默认先与最终 LevelName 相同，后续若存在“请求档位 != 实际档位”会再覆盖。
    /// </summary>
    private static SelectionResult CreateSelection(
        VentilationMode mode,
        string? levelName,
        double effectiveDemandAirVolume,
        MiniVentilationTrendState? miniTrend,
        VentilationAdjustmentTrendState? tranMiniAdjustmentTrend,
        VentilationAdjustmentTrendState? longitudinalAdjustmentTrend,
        CrossModeTransitionState? crossModeTransition) =>
        new()
        {
            Mode = mode,
            LevelName = levelName,
            RequestedLevelName = levelName,
            EffectiveDemandAirVolume = effectiveDemandAirVolume,
            MiniTrend = miniTrend,
            TranMiniAdjustmentTrend = tranMiniAdjustmentTrend,
            LongitudinalAdjustmentTrend = longitudinalAdjustmentTrend,
            CrossModeTransition = crossModeTransition
        };

    /// <summary>
    /// 最小通风趋势样本。
    /// 仅保留最近 3 个同方向温度点，用于识别“小幅但连续变化”的场景。
    /// </summary>
    private static MiniVentilationTrendState? UpdateMiniTrend(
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

    /// <summary>
    /// 调档趋势样本。
    /// 用于同模式内连续升/降档判断，保留同方向样本序列及起始时间。
    /// </summary>
    private static VentilationAdjustmentTrendState? UpdateAdjustmentTrend(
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
    /// 去极值平均。
    /// 当样本数 >= 3 时去掉一个最小值和一个最大值，降低异常点干扰。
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
    /// 跨模式逐步逼近规则。
    /// 例如 Mini -> Longitudinal 不会直接跳，而是必须先进入 Transitional。
    /// </summary>
    private static (VentilationMode Mode, string? LevelName) StepTowardDesiredMode(
        EnvironmentControlConfiguration configuration,
        VentilationMode currentMode,
        string? currentLevel,
        VentilationMode desiredMode)
    {
        if (currentMode == VentilationMode.MiniVentilation && desiredMode == VentilationMode.TransitionalVentilation)
        {
            return (VentilationMode.TransitionalVentilation, GetFirstTransitionalLevel(configuration));
        }

        if (currentMode == VentilationMode.TransitionalVentilation && desiredMode == VentilationMode.LongitudinalVentilation)
        {
            var lastTransitionalLevel = GetLastTransitionalLevel(configuration);
            var nextLevel = ResolveAdjacentTransitionalLevel(configuration, currentLevel, lastTransitionalLevel);
            return string.Equals(nextLevel, currentLevel, StringComparison.Ordinal)
                ? (VentilationMode.LongitudinalVentilation, GetFirstLongitudinalLevel(configuration))
                : (VentilationMode.TransitionalVentilation, nextLevel);
        }

        if (currentMode == VentilationMode.LongitudinalVentilation && desiredMode == VentilationMode.TransitionalVentilation)
        {
            var firstLongitudinalLevel = GetFirstLongitudinalLevel(configuration);
            var nextLevel = ResolveAdjacentLongitudinalLevel(configuration, currentLevel, firstLongitudinalLevel);
            return string.Equals(nextLevel, currentLevel, StringComparison.Ordinal)
                ? (VentilationMode.TransitionalVentilation, GetLastTransitionalLevel(configuration))
                : (VentilationMode.LongitudinalVentilation, nextLevel);
        }

        if (currentMode == VentilationMode.TransitionalVentilation && desiredMode == VentilationMode.MiniVentilation)
        {
            var firstTransitionalLevel = GetFirstTransitionalLevel(configuration);
            var nextLevel = ResolveAdjacentTransitionalLevel(configuration, currentLevel, firstTransitionalLevel);
            return string.Equals(nextLevel, currentLevel, StringComparison.Ordinal)
                ? (VentilationMode.MiniVentilation, null)
                : (VentilationMode.TransitionalVentilation, nextLevel);
        }

        if (currentMode == VentilationMode.MiniVentilation && desiredMode == VentilationMode.LongitudinalVentilation)
        {
            return (VentilationMode.TransitionalVentilation, GetFirstTransitionalLevel(configuration));
        }

        if (currentMode == VentilationMode.LongitudinalVentilation && desiredMode == VentilationMode.MiniVentilation)
        {
            return (VentilationMode.LongitudinalVentilation, ResolveAdjacentLongitudinalLevel(configuration, currentLevel, GetFirstLongitudinalLevel(configuration)));
        }

        return (desiredMode, null);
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

    private static string? GetFirstTransitionalLevel(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.TransitionalLevels.OrderBy(item => item.Sort).FirstOrDefault()?.LevelName;

    private static string? GetLastTransitionalLevel(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.TransitionalLevels.OrderBy(item => item.Sort).LastOrDefault()?.LevelName;

    private static string? GetFirstLongitudinalLevel(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.LongitudinalLevels.OrderBy(item => ExtractLevelIndex(item.LevelName)).FirstOrDefault()?.LevelName;

    private static double CalculateTransitionalMidpoint(TransitionalVentilationLevelConfiguration level) =>
        level.AirVolume.Count == 0 ? 0 : (level.AirVolume.Min() + level.AirVolume.Max()) / 2.0;

    private static string Format(double? value) => value?.ToString("0.###") ?? "null";

    private static bool IsSustainFan(FanUnitConfiguration fan) => fan.OperationMode == FanOperationMode.Sustain;

    private static bool IsCirculateFan(FanUnitConfiguration fan) => fan.OperationMode == FanOperationMode.Circulate;

    private static bool IsAlternateFan(FanUnitConfiguration fan) => fan.OperationMode == FanOperationMode.Alternately;

    /// <summary>
    /// ResolveSelection 的内部返回体。
    /// 把模式/档位收敛结果与趋势状态更新一起打包回主流程。
    /// </summary>
    private sealed class SelectionResult
    {
        public required VentilationMode Mode { get; init; }
        public string? LevelName { get; init; }
        public string? RequestedLevelName { get; init; }
        public required double EffectiveDemandAirVolume { get; init; }
        public MiniVentilationTrendState? MiniTrend { get; init; }
        public VentilationAdjustmentTrendState? TranMiniAdjustmentTrend { get; init; }
        public VentilationAdjustmentTrendState? LongitudinalAdjustmentTrend { get; init; }
        public CrossModeTransitionState? CrossModeTransition { get; init; }
    }
}
