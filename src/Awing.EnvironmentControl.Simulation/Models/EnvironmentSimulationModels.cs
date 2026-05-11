using Awing.EnvironmentControl.Domain.AIECCS.Models;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Execution;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Simulation.Models;

public enum EnvironmentSimulationStatus
{
    Stopped = 0,
    Paused = 1,
    Running = 2
}

public interface IControlTimeSource
{
    DateTimeOffset CurrentTime { get; }

    void Set(DateTimeOffset time);

    void Advance(TimeSpan delta);
}

public sealed class SimulationTimeSource(DateTimeOffset initialTime) : IControlTimeSource
{
    public DateTimeOffset CurrentTime { get; private set; } = initialTime;

    public void Set(DateTimeOffset time) => CurrentTime = time;

    public void Advance(TimeSpan delta) => CurrentTime = CurrentTime.Add(delta);
}

public interface IEnvironmentInputSource
{
    EnvironmentControlInput CreateInputFrame(DateTimeOffset timestamp);
}

public sealed class EnvironmentSimulationSignalProfile
{
    public double OutdoorTemperatureRatePerMinute { get; init; }
    public double IndoorTemperatureRatePerMinute { get; init; }
    public double HumidityRatePerMinute { get; init; }
    public double CO2RatePerMinute { get; init; }
    public double NH3RatePerMinute { get; init; }
    public double WindSpeedRatePerMinute { get; init; }
    public double PressureRatePerMinute { get; init; }
    public int? StepAfterSeconds { get; init; }
    public double OutdoorTemperatureStepDelta { get; init; }
    public double IndoorTemperatureStepDelta { get; init; }
    public double HumidityStepDelta { get; init; }
    public double CO2StepDelta { get; init; }
    public double NH3StepDelta { get; init; }
    public double WindSpeedStepDelta { get; init; }
    public double PressureStepDelta { get; init; }
    public IReadOnlyList<EnvironmentSimulationStepEvent> StepEvents { get; init; } = Array.Empty<EnvironmentSimulationStepEvent>();

    public static EnvironmentSimulationSignalProfile Empty { get; } = new();
}

public sealed class EnvironmentSimulationStepEvent
{
    public int AfterSeconds { get; init; }
    public double OutdoorTemperatureDelta { get; init; }
    public double IndoorTemperatureDelta { get; init; }
    public double HumidityDelta { get; init; }
    public double CO2Delta { get; init; }
    public double NH3Delta { get; init; }
    public double WindSpeedDelta { get; init; }
    public double PressureDelta { get; init; }
}

public sealed class SimulationEnvironmentInputSource : IEnvironmentInputSource, Awing.EnvironmentControl.Domain.Runtime.Controllers.IEnvironmentControlInputSource
{
    private EnvironmentControlInput _baselineInput = new() { Timestamp = DateTimeOffset.MinValue };

    public SimulationEnvironmentInputSource(
        EnvironmentControlInput input,
        DateTimeOffset anchorTime,
        EnvironmentSimulationSignalProfile? signalProfile = null)
    {
        _baselineInput = input;
        AnchorTime = anchorTime;
        SignalProfile = signalProfile ?? EnvironmentSimulationSignalProfile.Empty;
    }

    public EnvironmentControlInput BaselineInput => _baselineInput;
    public EnvironmentSimulationSignalProfile SignalProfile { get; private set; }
    public DateTimeOffset AnchorTime { get; private set; }

    public EnvironmentControlInput CreateInputFrame(DateTimeOffset timestamp) =>
        new()
        {
            Timestamp = timestamp,
            BatchStartTime = _baselineInput.BatchStartTime,
            DayAge = _baselineInput.DayAge,
            CurrentQuantity = _baselineInput.CurrentQuantity,
            IndoorAvgTemp = ApplySignal(_baselineInput.IndoorAvgTemp, SignalProfile.IndoorTemperatureRatePerMinute, SignalProfile.IndoorTemperatureStepDelta, timestamp, item => item.IndoorTemperatureDelta),
            OutdoorTemp = ApplySignal(_baselineInput.OutdoorTemp, SignalProfile.OutdoorTemperatureRatePerMinute, SignalProfile.OutdoorTemperatureStepDelta, timestamp, item => item.OutdoorTemperatureDelta),
            Humidity = ApplySignal(_baselineInput.Humidity, SignalProfile.HumidityRatePerMinute, SignalProfile.HumidityStepDelta, timestamp, item => item.HumidityDelta),
            CO2 = ApplySignal(_baselineInput.CO2, SignalProfile.CO2RatePerMinute, SignalProfile.CO2StepDelta, timestamp, item => item.CO2Delta),
            NH3 = ApplySignal(_baselineInput.NH3, SignalProfile.NH3RatePerMinute, SignalProfile.NH3StepDelta, timestamp, item => item.NH3Delta),
            WindSpeed = ApplySignal(_baselineInput.WindSpeed, SignalProfile.WindSpeedRatePerMinute, SignalProfile.WindSpeedStepDelta, timestamp, item => item.WindSpeedDelta),
            Pressure = ApplySignal(_baselineInput.Pressure, SignalProfile.PressureRatePerMinute, SignalProfile.PressureStepDelta, timestamp, item => item.PressureDelta),
            IsDaytime = _baselineInput.IsDaytime,
            HeatingActive = _baselineInput.HeatingActive,
            AllowDehumidification = _baselineInput.AllowDehumidification,
            AllowLongitudinalVentilation = _baselineInput.AllowLongitudinalVentilation,
            WetCurtainActive = _baselineInput.WetCurtainActive
        };

    public void Update(
        EnvironmentControlInput input,
        EnvironmentSimulationSignalProfile? signalProfile = null,
        DateTimeOffset? anchorTime = null)
    {
        var resolvedAnchorTime = anchorTime ?? AnchorTime;
        _baselineInput = CloneWithTimestamp(input, resolvedAnchorTime);
        SignalProfile = signalProfile ?? SignalProfile;
        AnchorTime = resolvedAnchorTime;
    }

    private double ElapsedMinutes(DateTimeOffset timestamp) =>
        (timestamp - AnchorTime).TotalMinutes;

    private double? ApplySignal(double? baseValue, double ratePerMinute, double stepDelta, DateTimeOffset timestamp, Func<EnvironmentSimulationStepEvent, double> selector) =>
        baseValue is null
            ? null
            : baseValue + (ElapsedMinutes(timestamp) * ratePerMinute) + ResolveStepDelta(stepDelta, timestamp, selector);

    private int? ApplySignal(int? baseValue, double ratePerMinute, double stepDelta, DateTimeOffset timestamp, Func<EnvironmentSimulationStepEvent, double> selector) =>
        baseValue is null
            ? null
            : (int)Math.Round(baseValue.Value + (ElapsedMinutes(timestamp) * ratePerMinute) + ResolveStepDelta(stepDelta, timestamp, selector), MidpointRounding.AwayFromZero);

    private double ResolveStepDelta(
        double legacyStepDelta,
        DateTimeOffset timestamp,
        Func<EnvironmentSimulationStepEvent, double> selector)
    {
        var totalStepDelta = SignalProfile.StepEvents.Count > 0
            ? SignalProfile.StepEvents
                .Where(item => item.AfterSeconds >= 0 && timestamp >= AnchorTime.AddSeconds(item.AfterSeconds))
                .Sum(selector)
            : 0;

        if (Math.Abs(totalStepDelta) > double.Epsilon)
        {
            return totalStepDelta;
        }

        if (SignalProfile.StepAfterSeconds is null
            || SignalProfile.StepAfterSeconds.Value < 0
            || timestamp < AnchorTime.AddSeconds(SignalProfile.StepAfterSeconds.Value))
        {
            return 0;
        }

        return legacyStepDelta;
    }

    private static EnvironmentControlInput CloneWithTimestamp(EnvironmentControlInput input, DateTimeOffset timestamp) =>
        new()
        {
            Timestamp = timestamp,
            BatchStartTime = input.BatchStartTime,
            DayAge = input.DayAge,
            CurrentQuantity = input.CurrentQuantity,
            IndoorAvgTemp = input.IndoorAvgTemp,
            OutdoorTemp = input.OutdoorTemp,
            Humidity = input.Humidity,
            CO2 = input.CO2,
            NH3 = input.NH3,
            WindSpeed = input.WindSpeed,
            Pressure = input.Pressure,
            IsDaytime = input.IsDaytime,
            HeatingActive = input.HeatingActive,
            AllowDehumidification = input.AllowDehumidification,
            AllowLongitudinalVentilation = input.AllowLongitudinalVentilation,
            WetCurtainActive = input.WetCurtainActive,
            IndoorTemperatureSensorAvailable = input.IndoorTemperatureSensorAvailable,
            OutdoorTemperatureSensorAvailable = input.OutdoorTemperatureSensorAvailable,
            HumiditySensorAvailable = input.HumiditySensorAvailable,
            CO2SensorAvailable = input.CO2SensorAvailable,
            NH3SensorAvailable = input.NH3SensorAvailable,
            PressureSensorAvailable = input.PressureSensorAvailable
        };
}

public sealed class EnvironmentSimulationOptions
{
    public DateTimeOffset StartTime { get; init; } = DateTimeOffset.Now;
    public TimeSpan SimulationStep { get; init; } = TimeSpan.FromSeconds(5);
    public double PlaybackSpeed { get; init; } = 20;
    public int PlanningCycleCount { get; init; } = 6;
    public TimeSpan FreezeLeadTime { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan AirInletLeadTime { get; init; } = TimeSpan.FromSeconds(5);
    public int MaxHistoryEntries { get; init; } = 720;

    public EnvironmentControlPlannerOptions ToPlannerOptions() =>
        new()
        {
            PlanningCycleCount = PlanningCycleCount,
            FreezeLeadTime = FreezeLeadTime,
            AirInletLeadTime = AirInletLeadTime
        };
}

public sealed class EnvironmentSimulationSession
{
    public required EnvironmentControlConfiguration Configuration { get; init; }
    public required IControlTimeSource TimeSource { get; init; }
    public required SimulationEnvironmentInputSource InputSource { get; init; }
    public required IControlCommandScheduler CommandScheduler { get; init; }
    public required EnvironmentSimulationOptions Options { get; set; }
    public EnvironmentSimulationStatus Status { get; set; } = EnvironmentSimulationStatus.Stopped;
    public EnvironmentControlState CurrentState { get; set; } = EnvironmentControlState.Empty;
    public EnvironmentControlInput? LastInputFrame { get; set; }
    public EnvironmentControlTickResult? LastTickResult { get; set; }
    public ControlCommandScheduleState CommandScheduleState { get; set; } = ControlCommandScheduleState.Empty;
    public List<ControlCommand> DispatchedCommands { get; } = [];
    public List<EnvironmentControlTickResult> TickHistory { get; } = [];
    public AieccsSimulationState AieccsState { get; } = new();
    public AieccsControlParameters AieccsControlParameters { get; set; } = AieccsControlParameters.Default;

    public void Reset(EnvironmentControlInput input, DateTimeOffset? startTime = null)
    {
        InputSource.Update(input);
        TimeSource.Set(startTime ?? Options.StartTime);
        Status = EnvironmentSimulationStatus.Stopped;
        CurrentState = EnvironmentControlState.Empty;
        LastInputFrame = null;
        LastTickResult = null;
        CommandScheduleState = ControlCommandScheduleState.Empty;
        DispatchedCommands.Clear();
        TickHistory.Clear();
        AieccsControlParameters = AieccsControlParameters.Default;
        AieccsState.CurrentState = new Domain.AIECCS.Models.AieccsCycleState(null, new Dictionary<string, Domain.AIECCS.Models.ParameterEstimate>());
        AieccsState.LastResult = null;
        AieccsState.History.Clear();
    }
}
