using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Ecs.Core.Models;

namespace Awing.EnvironmentControl.Ecs.Core.Services;

public sealed class EcsVentilationController
{
    public EcsTickResult Tick(
        EnvironmentControlConfiguration configuration,
        EcsInputSnapshot input,
        EcsControlState? state = null,
        EnvironmentControlPlannerOptions? options = null)
    {
        state ??= EcsControlState.Empty;
        options ??= new EnvironmentControlPlannerOptions();

        var events = new List<EcsSimulationEvent>();
        var temperatureCurve = InterpolateByDayAge(configuration.Ventilation.DayAgeTemperatureCurves, input.DayAge, item => item.DayAge, InterpolateTemperatureCurve);
        var ventilationCurve = InterpolateByDayAge(configuration.Ventilation.DayAgeVentilationCurves, input.DayAge, item => item.DayAge, InterpolateVentilationCurve);
        var weatherCurve = InterpolateByDayAge(configuration.Ventilation.DayAgeWeatherCurves, input.DayAge, item => item.DayAge, InterpolateWeatherCurve);
        var weightCurve = InterpolateByDayAge(configuration.Ventilation.DayAgeWeightCurves, input.DayAge, item => item.DayAge, InterpolateWeightCurve);
        var respiratoryCurve = InterpolateByDayAge(configuration.Ventilation.DayAgeRespiratoryCurves, input.DayAge, item => item.DayAge, InterpolateRespiratoryCurve);
        var respiratoryPoint = ResolveRespiratoryPoint(respiratoryCurve, input.OutdoorTemperature);

        var targetTemperature = temperatureCurve?.TargetTemperature ?? input.IndoorTemperature;
        var comfortTemperature = targetTemperature + (temperatureCurve?.ComfortTemperatureDeviation ?? 0d) + configuration.Ventilation.Rectification.ComfortTemperatureRect;
        var startLongTemperature = targetTemperature + (temperatureCurve?.StartLongWindTemperatureDeviation ?? 0d) + configuration.Ventilation.Rectification.StartLongWindTempDeviationRect;
        var minimumAirVolume = ResolveMinimumAirVolume(input.CurrentQuantity, weightCurve?.Weight, respiratoryPoint?.TargetValue, configuration.Ventilation.Rectification);
        var transitionalMin = Math.Max(0, (ventilationCurve?.TranVentMinValue ?? 0) + configuration.Ventilation.Rectification.TranVentMinValueRect);
        var transitionalMax = Math.Max(transitionalMin + 1, (ventilationCurve?.TranVentMaxValue ?? transitionalMin + 1) + configuration.Ventilation.Rectification.TranVentMaxValueRect);
        var maxAirVolumeLimit = Math.Max(transitionalMax, ventilationCurve?.MaxValueLimit ?? transitionalMax);

        var dTdt = ResolveRate(input.IndoorTemperature, state.PreviousIndoorTemperature);
        var dCO2dt = ResolveRate(input.CO2, state.PreviousCO2);
        var coldStress = dTdt < -0.5d || input.IndoorTemperature < targetTemperature - 0.5d;

        var temperatureAirVolume = ResolveTemperatureAirVolume(input.IndoorTemperature, comfortTemperature, startLongTemperature, transitionalMin, transitionalMax, maxAirVolumeLimit);
        var gasAirVolume = ResolveGasAirVolume(input, weatherCurve, configuration.Ventilation.GasRules, transitionalMin, transitionalMax, maxAirVolumeLimit);
        var humidityAirVolume = ResolveHumidityAirVolume(input, weatherCurve, configuration.Ventilation.Dehumidification, transitionalMin);
        var baseAirVolume = new[] { minimumAirVolume, temperatureAirVolume, gasAirVolume, humidityAirVolume }.Max();
        var feedForward = Math.Max(0, dTdt) * Math.Max(800d, transitionalMax * 0.06d);
        var behaviorAirVolume = Math.Max(0, dCO2dt) * 120d;
        var demandAirVolume = Clamp(baseAirVolume + feedForward + behaviorAirVolume, minimumAirVolume, maxAirVolumeLimit);

        var stepSeconds = state.LastTimestamp is null ? 5d : Math.Max(1d, (input.Timestamp - state.LastTimestamp.Value).TotalSeconds);
        var rampUp = Math.Max(600d, maxAirVolumeLimit * 0.08d * stepSeconds / 60d);
        var rampDown = coldStress ? 0d : Math.Max(300d, maxAirVolumeLimit * 0.04d * stepSeconds / 60d);
        var smoothAirVolume = state.PreviousSmoothAirVolume + Clamp(demandAirVolume - state.PreviousSmoothAirVolume, -rampDown, rampUp);

        var mode = ResolveMode(input, smoothAirVolume, transitionalMin, transitionalMax, startLongTemperature, state.CurrentMode);
        if (mode != state.CurrentMode)
        {
            events.Add(CreateEvent(input.Timestamp, "ModeChanged", "模式切换", $"{state.CurrentMode} -> {mode}"));
        }

        var cycleSeconds = mode == EcsVentilationMode.Tunnel
            ? Math.Max(60, configuration.Ventilation.Strategy.OperatingModeCycle.LongCycleTime)
            : Math.Max(60, configuration.Ventilation.Strategy.OperatingModeCycle.TranMiniCycleTime);
        var baseCycle = AdvanceCycleState(state, input.Timestamp, stepSeconds, mode, cycleSeconds);

        object? requestedLevel = mode == EcsVentilationMode.Tunnel
            ? ResolveLongitudinalLevel(configuration.Ventilation.LongitudinalLevels, smoothAirVolume)
            : ResolveTransitionalLevel(configuration.Ventilation.TransitionalLevels, smoothAirVolume);
        object? selectedLevel = ResolveDynamicLevel(
            configuration,
            mode,
            requestedLevel,
            state.CurrentCycle,
            smoothAirVolume,
            input,
            coldStress,
            events);
        var levelName = ResolveLevelName(selectedLevel);
        if (!string.Equals(levelName, state.CurrentLevelName, StringComparison.Ordinal))
        {
            events.Add(CreateEvent(input.Timestamp, "LevelChanged", "档位变化", $"{state.CurrentLevelName ?? "-"} -> {levelName}"));
        }

        var targetPressure = ResolveTargetPressure(configuration, input, mode);
        var plannedCycle = BuildCyclePlan(
            configuration,
            input,
            baseCycle,
            mode,
            selectedLevel,
            smoothAirVolume,
            demandAirVolume,
            maxAirVolumeLimit,
            targetPressure,
            state.CurrentAlternateSlot,
            ResolveLevelName(requestedLevel),
            events);

        var nextState = new EcsControlState
        {
            LastTimestamp = input.Timestamp,
            PreviousIndoorTemperature = input.IndoorTemperature,
            PreviousCO2 = input.CO2,
            PreviousDemandAirVolume = plannedCycle.PlannedAirVolume,
            PreviousSmoothAirVolume = smoothAirVolume,
            CurrentMode = mode,
            CurrentLevelName = levelName,
            LastModeChangeAt = mode == state.CurrentMode ? state.LastModeChangeAt : input.Timestamp,
            LastLevelChangeAt = string.Equals(levelName, state.CurrentLevelName, StringComparison.Ordinal) ? state.LastLevelChangeAt : input.Timestamp,
            CurrentCycleSequence = plannedCycle.CycleSequence,
            CurrentCycle = plannedCycle,
            CurrentAlternateSlot = ResolveNextAlternateSlot(state.CurrentAlternateSlot, selectedLevel, plannedCycle.AlternateRunCount)
        };

        return new EcsTickResult
        {
            Timestamp = input.Timestamp,
            Input = input,
            StateBefore = state,
            StateAfter = nextState,
            Mode = mode,
            LevelName = levelName,
            MinimumAirVolume = minimumAirVolume,
            TemperatureAirVolume = temperatureAirVolume,
            GasAirVolume = gasAirVolume,
            HumidityAirVolume = humidityAirVolume,
            DemandAirVolume = demandAirVolume,
            SmoothAirVolume = smoothAirVolume,
            PlannedAirVolume = plannedCycle.PlannedAirVolume,
            TargetPressure = targetPressure,
            MaxAirVolumeLimit = maxAirVolumeLimit,
            CurrentCycle = plannedCycle,
            Events = events,
            Reason = string.Join(Environment.NewLine,
                $"需求分解: Qmin={minimumAirVolume:F0}, Qtemp={temperatureAirVolume:F0}, Qgas={gasAirVolume:F0}, Qrh={humidityAirVolume:F0}",
                $"动态补偿: dT/dt={dTdt:F2}, dCO2/dt={dCO2dt:F2}, 冷应激={coldStress}, Qtarget={demandAirVolume:F0}, Qsmooth={smoothAirVolume:F0}",
                $"周期重排: Qdone={plannedCycle.ExecutedVolume:F0}m3, Qcycle={plannedCycle.RequiredCycleVolume:F0}m3, Qneed={plannedCycle.RemainingRequiredVolume:F0}m3, ONremain={plannedCycle.RemainingOnSeconds:F0}s",
                $"执行输出: mode={DisplayModeName(mode)}, request={plannedCycle.RequestedLevelName}, selected={plannedCycle.LevelName}, action={plannedCycle.DynamicLevelAction}, variable={plannedCycle.VariableFanFrequency}Hz/{plannedCycle.VariableAirVolume:F0}m3/h, inlet={plannedCycle.AirInletOpeningPercent:F0}%",
                $"负压闭环: target={targetPressure:F1}Pa, actual={input.Pressure:F1}Pa, planQ={plannedCycle.PlannedAirVolume:F0}m3/h, limit={maxAirVolumeLimit:F0}m3/h"),
            PlannerOptions = options
        };
    }

    private static string DisplayModeName(EcsVentilationMode mode) => mode switch
    {
        EcsVentilationMode.Mini => "最小通风",
        EcsVentilationMode.Transition => "过渡通风",
        EcsVentilationMode.Tunnel => "纵向通风",
        _ => mode.ToString()
    };

    private static EcsCyclePlan AdvanceCycleState(EcsControlState state, DateTimeOffset now, double stepSeconds, EcsVentilationMode mode, int cycleSeconds)
    {
        if (state.CurrentCycle is null)
        {
            return new EcsCyclePlan
            {
                CycleId = Guid.NewGuid(),
                CycleSequence = 1,
                StartTime = now,
                EndTime = now.AddSeconds(cycleSeconds),
                Mode = mode,
                ExecutedVolume = 0
            };
        }

        var executedVolume = state.CurrentCycle.ExecutedVolume + (state.PreviousDemandAirVolume * stepSeconds / 3600d);
        var sameMode = state.CurrentCycle.Mode == mode;
        var sameDuration = Math.Abs((state.CurrentCycle.EndTime - state.CurrentCycle.StartTime).TotalSeconds - cycleSeconds) < 0.5d;
        if (sameMode && sameDuration && now < state.CurrentCycle.EndTime)
        {
            return new EcsCyclePlan
            {
                CycleId = state.CurrentCycle.CycleId,
                CycleSequence = state.CurrentCycle.CycleSequence,
                StartTime = state.CurrentCycle.StartTime,
                EndTime = state.CurrentCycle.EndTime,
                Mode = mode,
                ExecutedVolume = executedVolume
            };
        }

        return new EcsCyclePlan
        {
            CycleId = Guid.NewGuid(),
            CycleSequence = state.CurrentCycle.CycleSequence + 1,
            StartTime = now,
            EndTime = now.AddSeconds(cycleSeconds),
            Mode = mode,
            ExecutedVolume = 0
        };
    }

    private static EcsCyclePlan BuildCyclePlan(
        EnvironmentControlConfiguration configuration,
        EcsInputSnapshot input,
        EcsCyclePlan baseCycle,
        EcsVentilationMode mode,
        object? selectedLevel,
        double smoothAirVolume,
        double demandAirVolume,
        double maxAirVolumeLimit,
        double targetPressure,
        int currentAlternateSlot,
        string requestedLevelName,
        ICollection<EcsSimulationEvent> events)
    {
        var remainingSeconds = Math.Max(1d, (baseCycle.EndTime - input.Timestamp).TotalSeconds);
        var totalCycleSeconds = Math.Max(1d, (baseCycle.EndTime - baseCycle.StartTime).TotalSeconds);
        var requiredCycleVolume = smoothAirVolume * totalCycleSeconds / 3600d;
        var remainingRequiredVolume = requiredCycleVolume - baseCycle.ExecutedVolume;

        var fixedFans = ResolveFixedFans(selectedLevel, mode);
        var variableFans = ResolveVariableFans(selectedLevel, mode);
        var sustainCapacity = fixedFans.Where(fan => fan.OperationMode == FanOperationMode.Sustain).Sum(fan => (double)fan.TotalAirVolume);
        var circulateFans = fixedFans.Where(fan => fan.OperationMode == FanOperationMode.Circulate).ToList();
        var alternateFans = fixedFans.Where(fan => fan.OperationMode == FanOperationMode.Alternately).ToList();
        var circulateCapacity = circulateFans.Sum(fan => (double)fan.TotalAirVolume);
        var alternateCapacity = alternateFans.Sum(fan => (double)fan.TotalAirVolume);
        var variableTarget = ResolveVariableTarget(configuration, variableFans, smoothAirVolume - sustainCapacity, maxAirVolumeLimit);

        var continuousCapacity = sustainCapacity + variableTarget.AirVolume;
        var continuousFutureVolume = continuousCapacity * remainingSeconds / 3600d;
        var timedRequiredVolume = remainingRequiredVolume - continuousFutureVolume;
        var minOpenDuration = selectedLevel is TransitionalVentilationLevelConfiguration transitional ? transitional.MinOpenDuration : 0;

        var alternateRunCount = 0;
        var timedCapacity = circulateCapacity;
        var onRemainSeconds = 0d;
        if (timedRequiredVolume > 0 && (circulateCapacity > 0 || alternateCapacity > 0))
        {
            onRemainSeconds = circulateCapacity <= 0 ? remainingSeconds : timedRequiredVolume * 3600d / Math.Max(circulateCapacity, 1d);
            if (onRemainSeconds > remainingSeconds && alternateFans.Count > 0)
            {
                var requiredAverageCapacity = timedRequiredVolume * 3600d / remainingSeconds;
                var residualAverageCapacity = Math.Max(0, requiredAverageCapacity - circulateCapacity);
                alternateRunCount = SelectAlternateRunCount(alternateFans, residualAverageCapacity);
                timedCapacity = circulateCapacity + alternateFans.OrderByDescending(fan => fan.TotalAirVolume).Take(alternateRunCount).Sum(fan => (double)fan.TotalAirVolume);
                onRemainSeconds = timedRequiredVolume * 3600d / Math.Max(timedCapacity, 1d);
            }

            onRemainSeconds = Clamp(onRemainSeconds, onRemainSeconds <= 0 ? 0 : minOpenDuration, remainingSeconds);
        }

        var plannedAirVolume = continuousCapacity + (timedCapacity > 0 && onRemainSeconds > 0 ? timedCapacity * (onRemainSeconds / remainingSeconds) : 0d);
        var inletOpening = Clamp((plannedAirVolume / Math.Max(maxAirVolumeLimit, 1d)) * 100d + ((targetPressure - input.Pressure) * 0.6d), 10, 100);
        var segments = BuildSegments(input.Timestamp, remainingSeconds, onRemainSeconds);
        var equipmentStates = BuildEquipmentStates(
            configuration,
            mode,
            ResolveLevelName(selectedLevel),
            input.Timestamp,
            inletOpening,
            fixedFans,
            variableFans,
            segments,
            currentAlternateSlot,
            alternateRunCount,
            variableTarget);

        events.Add(CreateEvent(input.Timestamp, "CycleReplan", "周期重排", $"Qdone={baseCycle.ExecutedVolume:F0}m3, Qneed={remainingRequiredVolume:F0}m3, ONremain={onRemainSeconds:F0}s"));

        return new EcsCyclePlan
        {
            CycleId = baseCycle.CycleId,
            CycleSequence = baseCycle.CycleSequence,
            StartTime = baseCycle.StartTime,
            EndTime = baseCycle.EndTime,
            Mode = mode,
            LevelName = ResolveLevelName(selectedLevel),
            TargetAirVolume = demandAirVolume,
            SmoothAirVolume = smoothAirVolume,
            PlannedAirVolume = plannedAirVolume,
            ExecutedVolume = baseCycle.ExecutedVolume,
            RequiredCycleVolume = requiredCycleVolume,
            RemainingRequiredVolume = remainingRequiredVolume,
            VariableFanFrequency = variableTarget.Frequency,
            VariableAirVolume = variableTarget.AirVolume,
            FanOpenDurationSeconds = (int)Math.Round(onRemainSeconds),
            AlternateRunCount = alternateRunCount,
            AirInletOpeningPercent = inletOpening,
            TargetPressure = targetPressure,
            RemainingOnSeconds = onRemainSeconds,
            AlternateStartSlot = currentAlternateSlot,
            RequestedLevelName = requestedLevelName,
            DynamicLevelAction = requestedLevelName == ResolveLevelName(selectedLevel) ? "保持" : "动态切档",
            Segments = segments,
            EquipmentStates = equipmentStates
        };
    }

    private static object? ResolveDynamicLevel(
        EnvironmentControlConfiguration configuration,
        EcsVentilationMode mode,
        object? requestedLevel,
        EcsCyclePlan? currentCycle,
        double smoothAirVolume,
        EcsInputSnapshot input,
        bool coldStress,
        ICollection<EcsSimulationEvent> events)
    {
        if (currentCycle is null || currentCycle.Mode != mode)
        {
            return requestedLevel;
        }

        if (mode == EcsVentilationMode.Transition)
        {
            var current = configuration.Ventilation.TransitionalLevels
                .OrderBy(item => item.Sort)
                .FirstOrDefault(item => string.Equals(item.LevelName, currentCycle.LevelName, StringComparison.Ordinal));
            var requested = requestedLevel as TransitionalVentilationLevelConfiguration;
            if (current is null || requested is null)
            {
                return requestedLevel;
            }

            if (requested.Sort > current.Sort)
            {
                var currentMax = current.AirVolume.Count == 0 ? 0 : current.AirVolume.Max();
                var saturating = smoothAirVolume > currentMax * 0.85d || currentCycle.RemainingOnSeconds >= (currentCycle.EndTime - input.Timestamp).TotalSeconds * 0.92d;
                if (saturating)
                {
                    var next = configuration.Ventilation.TransitionalLevels
                        .Where(item => item.Sort > current.Sort)
                        .OrderBy(item => item.Sort)
                        .FirstOrDefault() ?? requested;
                    if (!string.Equals(next.LevelName, current.LevelName, StringComparison.Ordinal))
                    {
                        events.Add(CreateEvent(input.Timestamp, "CycleUpgrade", "周期内升档", $"{current.LevelName} -> {next.LevelName}"));
                    }

                    return next;
                }

                return current;
            }

            if (requested.Sort < current.Sort)
            {
                var currentMin = current.AirVolume.Count == 0 ? 0 : current.AirVolume.Min();
                var canDowngrade = !coldStress
                    && smoothAirVolume < currentMin * 0.65d
                    && currentCycle.RemainingOnSeconds <= Math.Max(5d, (currentCycle.EndTime - input.Timestamp).TotalSeconds * 0.08d);
                if (canDowngrade)
                {
                    var previous = configuration.Ventilation.TransitionalLevels
                        .Where(item => item.Sort < current.Sort)
                        .OrderByDescending(item => item.Sort)
                        .FirstOrDefault() ?? requested;
                    if (!string.Equals(previous.LevelName, current.LevelName, StringComparison.Ordinal))
                    {
                        events.Add(CreateEvent(input.Timestamp, "CycleDowngrade", "周期内降档", $"{current.LevelName} -> {previous.LevelName}"));
                    }

                    return previous;
                }

                return current;
            }

            return current;
        }

        if (mode == EcsVentilationMode.Tunnel)
        {
            var ordered = configuration.Ventilation.LongitudinalLevels
                .OrderBy(item => ExtractLevelOrder(item.LevelName))
                .ToList();
            var current = ordered.FirstOrDefault(item => string.Equals(item.LevelName, currentCycle.LevelName, StringComparison.Ordinal));
            var requested = requestedLevel as LongitudinalVentilationLevelConfiguration;
            if (current is null || requested is null)
            {
                return requestedLevel;
            }

            var currentIndex = ordered.IndexOf(current);
            var requestedIndex = ordered.IndexOf(requested);
            if (requestedIndex > currentIndex && smoothAirVolume > current.LevelAirVolume * 0.88d)
            {
                var nextIndex = Math.Min(currentIndex + 1, ordered.Count - 1);
                var next = ordered[nextIndex];
                if (!string.Equals(next.LevelName, current.LevelName, StringComparison.Ordinal))
                {
                    events.Add(CreateEvent(input.Timestamp, "CycleUpgrade", "周期内升档", $"{current.LevelName} -> {next.LevelName}"));
                }

                return next;
            }

            if (requestedIndex < currentIndex && !coldStress && smoothAirVolume < current.LevelAirVolume * 0.7d)
            {
                var previousIndex = Math.Max(currentIndex - 1, 0);
                var previous = ordered[previousIndex];
                if (!string.Equals(previous.LevelName, current.LevelName, StringComparison.Ordinal))
                {
                    events.Add(CreateEvent(input.Timestamp, "CycleDowngrade", "周期内降档", $"{current.LevelName} -> {previous.LevelName}"));
                }

                return previous;
            }

            return current;
        }

        return requestedLevel;
    }

    private static IReadOnlyList<EcsCycleSegment> BuildSegments(DateTimeOffset now, double remainingSeconds, double onRemainSeconds)
    {
        if (onRemainSeconds <= 0)
        {
            return Array.Empty<EcsCycleSegment>();
        }

        if (onRemainSeconds >= remainingSeconds - 0.1d)
        {
            return new[]
            {
                new EcsCycleSegment
                {
                    StartTime = now,
                    EndTime = now.AddSeconds(remainingSeconds),
                    IsOn = true
                }
            };
        }

        var segmentCount = (int)Math.Clamp(Math.Round(remainingSeconds / Math.Max(onRemainSeconds, 1d)), 1, 6);
        var onPerSegment = onRemainSeconds / segmentCount;
        var gap = Math.Max(0d, (remainingSeconds - onRemainSeconds) / segmentCount);
        var cursor = now;
        var segments = new List<EcsCycleSegment>(segmentCount);
        for (var index = 0; index < segmentCount; index++)
        {
            var start = cursor.AddSeconds(gap * 0.5d);
            var end = start.AddSeconds(onPerSegment);
            segments.Add(new EcsCycleSegment
            {
                StartTime = start,
                EndTime = end,
                IsOn = true
            });

            cursor = end.AddSeconds(gap * 0.5d);
        }

        return segments;
    }

    private static IReadOnlyList<EcsEquipmentState> BuildEquipmentStates(
        EnvironmentControlConfiguration configuration,
        EcsVentilationMode mode,
        string levelName,
        DateTimeOffset now,
        double inletOpening,
        IReadOnlyList<FanUnitConfiguration> fixedFans,
        IReadOnlyList<VariableFanUnitConfiguration> variableFans,
        IReadOnlyList<EcsCycleSegment> segments,
        int currentAlternateSlot,
        int alternateRunCount,
        VariableTarget variableTarget)
    {
        var states = new List<EcsEquipmentState>();
        states.AddRange(BuildAirInletStates(configuration, mode, levelName, inletOpening));

        var onNow = segments.Any(segment => segment.IsOn && now >= segment.StartTime && now < segment.EndTime);
        var displayOrder = 100;

        foreach (var fan in fixedFans.Where(fan => fan.OperationMode == FanOperationMode.Sustain))
        {
            states.Add(new EcsEquipmentState
            {
                Kind = EcsEquipmentKind.SustainFan,
                Name = fan.Name ?? $"Sustain-{displayOrder}",
                GroupName = "持续风机",
                IsEnabled = true,
                IsSelected = true,
                IsActive = true,
                OutputPercent = 100,
                Capacity = fan.TotalAirVolume,
                Detail = $"持续运行 {fan.TotalAirVolume} m3/h",
                DisplayOrder = displayOrder++
            });
        }

        foreach (var fan in fixedFans.Where(fan => fan.OperationMode == FanOperationMode.Circulate))
        {
            states.Add(new EcsEquipmentState
            {
                Kind = EcsEquipmentKind.CirculateFan,
                Name = fan.Name ?? $"Circulate-{displayOrder}",
                GroupName = "循环风机",
                IsEnabled = true,
                IsSelected = true,
                IsActive = onNow,
                OutputPercent = onNow ? 100 : 0,
                Capacity = fan.TotalAirVolume,
                Detail = onNow ? $"当前 ON 段运行 {fan.TotalAirVolume} m3/h" : "参与本周期，当前等待 ON 段",
                DisplayOrder = displayOrder++
            });
        }

        var alternateFans = fixedFans.Where(fan => fan.OperationMode == FanOperationMode.Alternately).ToList();
        var activeAlternateNames = ResolveActiveAlternateNames(alternateFans, currentAlternateSlot, alternateRunCount);
        foreach (var fan in alternateFans)
        {
            var selected = activeAlternateNames.Contains(fan.Name ?? string.Empty);
            states.Add(new EcsEquipmentState
            {
                Kind = EcsEquipmentKind.AlternateFan,
                Name = fan.Name ?? $"Alternate-{displayOrder}",
                GroupName = "交替风机",
                IsEnabled = true,
                IsSelected = selected,
                IsActive = selected && onNow,
                OutputPercent = selected && onNow ? 100 : 0,
                Capacity = fan.TotalAirVolume,
                Detail = selected
                    ? (onNow ? $"当前轮值并运行 {fan.TotalAirVolume} m3/h" : "已入选轮值，等待 ON 段")
                    : "本周期未入选轮值",
                DisplayOrder = displayOrder++
            });
        }

        foreach (var fan in variableFans)
        {
            states.Add(new EcsEquipmentState
            {
                Kind = EcsEquipmentKind.VariableFan,
                Name = fan.Name ?? fan.ModelName ?? $"Variable-{displayOrder}",
                GroupName = "变频风机",
                IsEnabled = true,
                IsSelected = variableTarget.Frequency > 0,
                IsActive = variableTarget.Frequency > 0,
                OutputPercent = Math.Clamp(variableTarget.Frequency / 50d * 100d, 0, 120),
                Capacity = variableTarget.AirVolume,
                Detail = variableTarget.Frequency > 0
                    ? $"频率 {variableTarget.Frequency} Hz / 风量 {variableTarget.AirVolume:F0} m3/h"
                    : "当前频率 0 Hz",
                DisplayOrder = displayOrder++
            });
        }

        return states.OrderBy(item => item.DisplayOrder).ToList();
    }

    private static IReadOnlyList<EcsEquipmentState> BuildAirInletStates(
        EnvironmentControlConfiguration configuration,
        EcsVentilationMode mode,
        string levelName,
        double inletOpening)
    {
        var modeName = mode == EcsVentilationMode.Tunnel ? "LongitudinalVentilation" : "TransitionalVentilation";
        var mapping = configuration.Ventilation.AirInlet.LevelMappings.FirstOrDefault(item =>
            string.Equals(item.LevelName, levelName, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.VentilationMode, modeName, StringComparison.OrdinalIgnoreCase));

        var mappedItems = mapping?.AirInlets
            .Where(item => item.IsActive)
            .ToDictionary(item => item.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, AirInletOpeningItemConfiguration>(StringComparer.OrdinalIgnoreCase);

        var states = new List<EcsEquipmentState>();
        for (var index = 0; index < configuration.Ventilation.AirInlet.Equipments.Count; index++)
        {
            var equipment = configuration.Ventilation.AirInlet.Equipments[index];
            var name = equipment.Name ?? $"AirInlet-{index + 1}";
            var selected = mappedItems.TryGetValue(name, out var mappedItem);
            var openingPercent = selected
                ? Math.Clamp(mappedItem!.OpeningPercentage * inletOpening / 100d, 0, 100)
                : 0d;

            states.Add(new EcsEquipmentState
            {
                Kind = EcsEquipmentKind.AirInlet,
                Name = name,
                GroupName = "进风口",
                IsEnabled = equipment.IsActive,
                IsSelected = selected,
                IsActive = selected && openingPercent > 0.1d,
                OutputPercent = openingPercent,
                Capacity = equipment.Quantity,
                Detail = selected ? $"开度 {openingPercent:F0}% / 数量 {equipment.Quantity}" : "当前档位未映射",
                DisplayOrder = index
            });
        }

        return states;
    }

    private static HashSet<string> ResolveActiveAlternateNames(
        IReadOnlyList<FanUnitConfiguration> alternateFans,
        int startSlot,
        int alternateRunCount)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (alternateFans.Count == 0 || alternateRunCount <= 0)
        {
            return names;
        }

        for (var index = 0; index < Math.Min(alternateRunCount, alternateFans.Count); index++)
        {
            var slot = (startSlot + index) % alternateFans.Count;
            names.Add(alternateFans[slot].Name ?? string.Empty);
        }

        return names;
    }

    private static EcsVentilationMode ResolveMode(EcsInputSnapshot input, double smoothAirVolume, double transitionalMin, double transitionalMax, double startLongTemperature, EcsVentilationMode previousMode)
    {
        if (input.AllowLongitudinalVentilation && (input.IndoorTemperature >= startLongTemperature || smoothAirVolume > transitionalMax * 1.05d))
        {
            return EcsVentilationMode.Tunnel;
        }

        if (previousMode == EcsVentilationMode.Tunnel && input.IndoorTemperature > startLongTemperature - 1d)
        {
            return EcsVentilationMode.Transition;
        }

        return smoothAirVolume <= Math.Max(transitionalMin, 1d) * 1.05d
            ? EcsVentilationMode.Mini
            : EcsVentilationMode.Transition;
    }

    private static double ResolveTemperatureAirVolume(double indoorTemperature, double comfortTemperature, double startLongTemperature, double transitionalMin, double transitionalMax, double maxLimit)
    {
        if (indoorTemperature <= comfortTemperature)
        {
            return 0;
        }

        if (indoorTemperature >= startLongTemperature)
        {
            return Clamp(transitionalMax + ((indoorTemperature - startLongTemperature) * Math.Max(1200d, transitionalMax * 0.08d)), transitionalMin, maxLimit);
        }

        return Lerp(transitionalMin, transitionalMax, Normalize(indoorTemperature, comfortTemperature, startLongTemperature));
    }

    private static double ResolveMinimumAirVolume(int quantity, double? weight, double? respiratoryTarget, VentilationRectificationConfiguration rectification)
    {
        if (weight is null || respiratoryTarget is null)
        {
            return Math.Max(0, rectification.MiniVentilationQuantityRect);
        }

        return Math.Max(0, quantity * weight.Value * (respiratoryTarget.Value + rectification.MiniRespiratoryCapacityRect) + rectification.MiniVentilationQuantityRect);
    }

    private static double ResolveGasAirVolume(EcsInputSnapshot input, DayAgeWeatherCurveEntry? weatherCurve, IReadOnlyList<GasRuleConfiguration> gasRules, double transitionalMin, double transitionalMax, double maxLimit)
    {
        if (weatherCurve is null)
        {
            return 0;
        }

        var co2Rule = gasRules.FirstOrDefault(rule => rule.GasKind == GasKind.CO2);
        var nh3Rule = gasRules.FirstOrDefault(rule => rule.GasKind == GasKind.NH3);
        return Math.Max(
            ResolveSingleGasAirVolume(input.CO2, weatherCurve.CO2UpperLimit, co2Rule, transitionalMin, transitionalMax, maxLimit),
            ResolveSingleGasAirVolume(input.NH3, weatherCurve.NH3UpperLimit, nh3Rule, transitionalMin, transitionalMax, maxLimit));
    }

    private static double ResolveSingleGasAirVolume(int actual, int upperLimit, GasRuleConfiguration? rule, double transitionalMin, double transitionalMax, double maxLimit)
    {
        if (actual <= upperLimit)
        {
            return 0;
        }

        var addRatio = 1d + ((rule?.ExceedUpperLimitAirVolumeAdd ?? 25) / 100d);
        var severity = Math.Clamp((actual - upperLimit) / Math.Max(upperLimit * 0.35d, 1d), 0, 1.5d);
        return Clamp(Lerp(transitionalMin * addRatio, transitionalMax * addRatio, severity), transitionalMin, maxLimit);
    }

    private static double ResolveHumidityAirVolume(EcsInputSnapshot input, DayAgeWeatherCurveEntry? weatherCurve, DehumidificationBusinessConfiguration dehumidification, double transitionalMin)
    {
        if (!input.AllowDehumidification || weatherCurve is null || !dehumidification.EnabledStatus)
        {
            return 0;
        }

        var threshold = weatherCurve.TargetHumidity + dehumidification.StartDisposeHumidityDeviation;
        if (input.Humidity < threshold)
        {
            return 0;
        }

        return transitionalMin * (1d + (dehumidification.DisposeHumidityAirVolumeAdd / 100d));
    }

    private static double ResolveTargetPressure(EnvironmentControlConfiguration configuration, EcsInputSnapshot input, EcsVentilationMode mode)
    {
        if (mode == EcsVentilationMode.Tunnel)
        {
            return configuration.Ventilation.NegativePressure.Longitudinal.IsActive
                ? configuration.Ventilation.NegativePressure.Longitudinal.TargetPressure
                : 20d;
        }

        var transitional = configuration.Ventilation.NegativePressure.Transitional;
        if (!transitional.IsActive)
        {
            return 18d;
        }

        var useDiff = string.Equals(transitional.PerformanceMode, "TemperatureDifference", StringComparison.OrdinalIgnoreCase);
        var x = useDiff ? input.IndoorTemperature - input.OutdoorTemperature : input.OutdoorTemperature;
        var lowPoint = useDiff ? transitional.LowTempDiff : transitional.LowTemp;
        var highPoint = useDiff ? transitional.HighTempDiff : transitional.HighTemp;
        var lowPressure = useDiff ? transitional.LowTempDiffPressure : transitional.LowTempPressure;
        var highPressure = useDiff ? transitional.HighTempDiffPressure : transitional.HighTempPressure;
        return Lerp(lowPressure, highPressure, Normalize(x, lowPoint, highPoint));
    }

    private static VariableTarget ResolveVariableTarget(EnvironmentControlConfiguration configuration, IReadOnlyList<VariableFanUnitConfiguration> variableFans, double residualDemand, double maxAirVolumeLimit)
    {
        if (variableFans.Count == 0 || residualDemand <= 0)
        {
            return new VariableTarget(0, 0);
        }

        var maxAirVolume = 0d;
        var frequencies = new List<int>();
        foreach (var variableFan in variableFans)
        {
            var settings = configuration.Ventilation.VariableFanSettings.FirstOrDefault(item =>
                string.Equals(item.Name, variableFan.Name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.ModelName, variableFan.ModelName, StringComparison.OrdinalIgnoreCase));
            if (settings is null)
            {
                continue;
            }

            frequencies.Add(settings.MaxOpenFrequency);
            var contrasts = configuration.Ventilation.VariableFanModelAirVolumeContrasts
                .Where(item => string.Equals(item.ModelName, settings.ModelName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            maxAirVolume += contrasts.Count == 0 ? maxAirVolumeLimit * 0.1d : contrasts.Max(item => (double)item.AirVolume);
        }

        if (maxAirVolume <= 0 || frequencies.Count == 0)
        {
            return new VariableTarget(0, 0);
        }

        var targetAirVolume = Clamp(residualDemand, 0, maxAirVolume);
        var ratio = targetAirVolume / maxAirVolume;
        return new VariableTarget((int)Math.Round(frequencies.Average() * ratio), targetAirVolume);
    }

    private static int ResolveNextAlternateSlot(int currentAlternateSlot, object? selectedLevel, int alternateRunCount)
    {
        var alternateFanCount = ResolveFixedFans(selectedLevel, EcsVentilationMode.Transition).Count(fan => fan.OperationMode == FanOperationMode.Alternately);
        if (alternateFanCount == 0 || alternateRunCount <= 0)
        {
            return currentAlternateSlot;
        }

        return (currentAlternateSlot + alternateRunCount) % alternateFanCount;
    }

    private static int SelectAlternateRunCount(IReadOnlyList<FanUnitConfiguration> alternateFans, double requiredCapacity)
    {
        if (requiredCapacity <= 0)
        {
            return 0;
        }

        double accumulated = 0;
        for (var index = 0; index < alternateFans.Count; index++)
        {
            accumulated += alternateFans[index].TotalAirVolume;
            if (accumulated >= requiredCapacity)
            {
                return index + 1;
            }
        }

        return alternateFans.Count;
    }

    private static IReadOnlyList<FanUnitConfiguration> ResolveFixedFans(object? selectedLevel, EcsVentilationMode mode) =>
        mode == EcsVentilationMode.Tunnel
            ? (selectedLevel as LongitudinalVentilationLevelConfiguration)?.VenFanUnitList ?? Array.Empty<FanUnitConfiguration>()
            : (selectedLevel as TransitionalVentilationLevelConfiguration)?.FanUnitList ?? Array.Empty<FanUnitConfiguration>();

    private static IReadOnlyList<VariableFanUnitConfiguration> ResolveVariableFans(object? selectedLevel, EcsVentilationMode mode) =>
        mode == EcsVentilationMode.Tunnel
            ? (selectedLevel as LongitudinalVentilationLevelConfiguration)?.VariableFanUnitList ?? Array.Empty<VariableFanUnitConfiguration>()
            : (selectedLevel as TransitionalVentilationLevelConfiguration)?.VariableFanUnitList ?? Array.Empty<VariableFanUnitConfiguration>();

    private static string ResolveLevelName(object? selectedLevel) =>
        selectedLevel switch
        {
            TransitionalVentilationLevelConfiguration transitional => transitional.LevelName ?? "-",
            LongitudinalVentilationLevelConfiguration longitudinal => longitudinal.LevelName ?? "-",
            _ => "-"
        };

    private static TransitionalVentilationLevelConfiguration? ResolveTransitionalLevel(IReadOnlyList<TransitionalVentilationLevelConfiguration> levels, double targetAirVolume)
    {
        var ordered = levels.OrderBy(item => item.Sort).ToList();
        foreach (var level in ordered)
        {
            if (level.AirVolume.Count == 0)
            {
                continue;
            }

            if (targetAirVolume >= level.AirVolume.Min() && targetAirVolume <= level.AirVolume.Max())
            {
                return level;
            }
        }

        return ordered.OrderBy(level =>
        {
            if (level.AirVolume.Count == 0)
            {
                return double.MaxValue;
            }

            return Math.Abs(((level.AirVolume.Min() + level.AirVolume.Max()) / 2d) - targetAirVolume);
        }).FirstOrDefault();
    }

    private static LongitudinalVentilationLevelConfiguration? ResolveLongitudinalLevel(IReadOnlyList<LongitudinalVentilationLevelConfiguration> levels, double targetAirVolume) =>
        levels.OrderBy(level => Math.Abs(level.LevelAirVolume - targetAirVolume)).FirstOrDefault();

    private static int ExtractLevelOrder(string? levelName)
    {
        if (string.IsNullOrWhiteSpace(levelName))
        {
            return 0;
        }

        var digits = new string(levelName.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var value) ? value : 0;
    }

    private static double ResolveRate(double current, double? previous) => previous is null ? 0d : current - previous.Value;
    private static double ResolveRate(int current, int? previous) => previous is null ? 0d : current - previous.Value;

    private static EcsSimulationEvent CreateEvent(DateTimeOffset timestamp, string type, string label, string details) =>
        new()
        {
            Timestamp = timestamp,
            Type = type,
            Label = label,
            Details = details
        };

    private static double Clamp(double value, double min, double max) => Math.Min(Math.Max(value, min), max);

    private static double Normalize(double value, double min, double max)
    {
        if (Math.Abs(max - min) < double.Epsilon)
        {
            return 0;
        }

        return Clamp((value - min) / (max - min), 0, 1);
    }

    private static double Lerp(double from, double to, double ratio) => from + ((to - from) * Clamp(ratio, 0, 1));

    private static T? InterpolateByDayAge<T>(IReadOnlyList<T> source, int dayAge, Func<T, int> selector, Func<T, T, double, T> interpolate)
        where T : class
    {
        if (source.Count == 0)
        {
            return null;
        }

        var ordered = source.OrderBy(selector).ToList();
        if (dayAge <= selector(ordered[0]))
        {
            return ordered[0];
        }

        if (dayAge >= selector(ordered[^1]))
        {
            return ordered[^1];
        }

        for (var index = 0; index < ordered.Count - 1; index++)
        {
            var lower = ordered[index];
            var upper = ordered[index + 1];
            var lowerAge = selector(lower);
            var upperAge = selector(upper);
            if (dayAge < lowerAge || dayAge > upperAge)
            {
                continue;
            }

            var ratio = (dayAge - lowerAge) / (double)(upperAge - lowerAge);
            return interpolate(lower, upper, ratio);
        }

        return ordered[^1];
    }

    private static OutdoorRespiratoryPoint? ResolveRespiratoryPoint(DayAgeRespiratoryCurveEntry? curve, double outdoorTemperature)
    {
        if (curve is null || curve.Points.Count == 0)
        {
            return null;
        }

        var ordered = curve.Points.OrderBy(item => item.OutdoorTemp).ToList();
        if (outdoorTemperature <= ordered[0].OutdoorTemp)
        {
            return ordered[0];
        }

        if (outdoorTemperature >= ordered[^1].OutdoorTemp)
        {
            return ordered[^1];
        }

        for (var index = 0; index < ordered.Count - 1; index++)
        {
            var lower = ordered[index];
            var upper = ordered[index + 1];
            if (outdoorTemperature < lower.OutdoorTemp || outdoorTemperature > upper.OutdoorTemp)
            {
                continue;
            }

            var ratio = (outdoorTemperature - lower.OutdoorTemp) / (upper.OutdoorTemp - lower.OutdoorTemp);
            return new OutdoorRespiratoryPoint
            {
                OutdoorTemp = (int)Math.Round(outdoorTemperature),
                TargetValue = Lerp(lower.TargetValue, upper.TargetValue, ratio)
            };
        }

        return ordered[^1];
    }

    private static DayAgeTemperatureCurveEntry InterpolateTemperatureCurve(DayAgeTemperatureCurveEntry lower, DayAgeTemperatureCurveEntry upper, double ratio) =>
        new()
        {
            DayAge = (int)Math.Round(Lerp(lower.DayAge, upper.DayAge, ratio)),
            TargetTemperature = Lerp(lower.TargetTemperature, upper.TargetTemperature, ratio),
            ComfortTemperatureDeviation = Lerp(lower.ComfortTemperatureDeviation, upper.ComfortTemperatureDeviation, ratio),
            LowAlarmTemperatureDeviation = Lerp(lower.LowAlarmTemperatureDeviation, upper.LowAlarmTemperatureDeviation, ratio),
            UpperAlarmTemperatureDeviation = Lerp(lower.UpperAlarmTemperatureDeviation, upper.UpperAlarmTemperatureDeviation, ratio),
            LongUpperAlarmTemperatureDeviation = Lerp(lower.LongUpperAlarmTemperatureDeviation, upper.LongUpperAlarmTemperatureDeviation, ratio),
            StartHeatingTemperatureDeviation = Lerp(lower.StartHeatingTemperatureDeviation, upper.StartHeatingTemperatureDeviation, ratio),
            StartLongWindTemperatureDeviation = Lerp(lower.StartLongWindTemperatureDeviation, upper.StartLongWindTemperatureDeviation, ratio),
            StartRefrigerationTemperatureDeviation = Lerp(lower.StartRefrigerationTemperatureDeviation, upper.StartRefrigerationTemperatureDeviation, ratio)
        };

    private static DayAgeVentilationCurveEntry InterpolateVentilationCurve(DayAgeVentilationCurveEntry lower, DayAgeVentilationCurveEntry upper, double ratio) =>
        new()
        {
            DayAge = (int)Math.Round(Lerp(lower.DayAge, upper.DayAge, ratio)),
            TranVentMinValue = (int)Math.Round(Lerp(lower.TranVentMinValue, upper.TranVentMinValue, ratio)),
            TranVentMaxValue = (int)Math.Round(Lerp(lower.TranVentMaxValue, upper.TranVentMaxValue, ratio)),
            MaxValueLimit = (int)Math.Round(Lerp(lower.MaxValueLimit, upper.MaxValueLimit, ratio)),
            LongVentLevelLimit = (int)Math.Round(Lerp(lower.LongVentLevelLimit, upper.LongVentLevelLimit, ratio))
        };

    private static DayAgeWeatherCurveEntry InterpolateWeatherCurve(DayAgeWeatherCurveEntry lower, DayAgeWeatherCurveEntry upper, double ratio) =>
        new()
        {
            DayAge = (int)Math.Round(Lerp(lower.DayAge, upper.DayAge, ratio)),
            HumidityHeatCompCoefficient = Lerp(lower.HumidityHeatCompCoefficient, upper.HumidityHeatCompCoefficient, ratio),
            AirCoolingCompCoefficient = Lerp(lower.AirCoolingCompCoefficient, upper.AirCoolingCompCoefficient, ratio),
            CO2UpperLimit = (int)Math.Round(Lerp(lower.CO2UpperLimit, upper.CO2UpperLimit, ratio)),
            CO2LowerLimit = (int)Math.Round(Lerp(lower.CO2LowerLimit, upper.CO2LowerLimit, ratio)),
            NH3UpperLimit = (int)Math.Round(Lerp(lower.NH3UpperLimit, upper.NH3UpperLimit, ratio)),
            HeatStressIndex = Lerp(lower.HeatStressIndex, upper.HeatStressIndex, ratio),
            TargetHumidity = Lerp(lower.TargetHumidity, upper.TargetHumidity, ratio)
        };

    private static DayAgeWeightCurveEntry InterpolateWeightCurve(DayAgeWeightCurveEntry lower, DayAgeWeightCurveEntry upper, double ratio) =>
        new()
        {
            DayAge = (int)Math.Round(Lerp(lower.DayAge, upper.DayAge, ratio)),
            Weight = Lerp(lower.Weight, upper.Weight, ratio)
        };

    private static DayAgeRespiratoryCurveEntry InterpolateRespiratoryCurve(DayAgeRespiratoryCurveEntry lower, DayAgeRespiratoryCurveEntry upper, double ratio)
    {
        var temps = lower.Points.Select(item => item.OutdoorTemp).Union(upper.Points.Select(item => item.OutdoorTemp)).OrderBy(item => item).ToList();
        var points = new List<OutdoorRespiratoryPoint>(temps.Count);
        foreach (var temp in temps)
        {
            var lowerValue = lower.Points.FirstOrDefault(item => item.OutdoorTemp == temp)?.TargetValue
                ?? lower.Points.OrderBy(item => Math.Abs(item.OutdoorTemp - temp)).First().TargetValue;
            var upperValue = upper.Points.FirstOrDefault(item => item.OutdoorTemp == temp)?.TargetValue
                ?? upper.Points.OrderBy(item => Math.Abs(item.OutdoorTemp - temp)).First().TargetValue;
            points.Add(new OutdoorRespiratoryPoint
            {
                OutdoorTemp = temp,
                TargetValue = Lerp(lowerValue, upperValue, ratio)
            });
        }

        return new DayAgeRespiratoryCurveEntry
        {
            DayAge = (int)Math.Round(Lerp(lower.DayAge, upper.DayAge, ratio)),
            Points = points
        };
    }

    private readonly record struct VariableTarget(int Frequency, double AirVolume);
}
