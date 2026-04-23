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
    EnvironmentControlInputFrame CreateInputFrame(DateTimeOffset timestamp);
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

    public static EnvironmentSimulationSignalProfile Empty { get; } = new();
}

public sealed class ScenarioEnvironmentInputSource : IEnvironmentInputSource, Awing.EnvironmentControl.Domain.Runtime.Controllers.IEnvironmentControlInputSource
{
    public ScenarioEnvironmentInputSource(
        EnvironmentControlScenario scenario,
        DateTimeOffset anchorTime,
        EnvironmentSimulationSignalProfile? signalProfile = null)
    {
        Scenario = scenario;
        AnchorTime = anchorTime;
        SignalProfile = signalProfile ?? EnvironmentSimulationSignalProfile.Empty;
    }

    public EnvironmentControlScenario Scenario { get; private set; }
    public EnvironmentSimulationSignalProfile SignalProfile { get; private set; }
    public DateTimeOffset AnchorTime { get; private set; }

    public EnvironmentControlInputFrame CreateInputFrame(DateTimeOffset timestamp) =>
        new()
        {
            Timestamp = timestamp,
            BatchStartTime = Scenario.BatchStartTime,
            DayAge = Scenario.OverrideDayAge,
            CurrentQuantity = Scenario.OverrideCurrentQuantity,
            IndoorAvgTemp = ApplySignal(Scenario.IndoorAverageTemperature, SignalProfile.IndoorTemperatureRatePerMinute, SignalProfile.IndoorTemperatureStepDelta, timestamp),
            OutdoorTemp = ApplySignal(Scenario.OutdoorTemperature, SignalProfile.OutdoorTemperatureRatePerMinute, SignalProfile.OutdoorTemperatureStepDelta, timestamp),
            Humidity = ApplySignal(Scenario.IndoorHumidity, SignalProfile.HumidityRatePerMinute, SignalProfile.HumidityStepDelta, timestamp),
            CO2 = ApplySignal(Scenario.CO2, SignalProfile.CO2RatePerMinute, SignalProfile.CO2StepDelta, timestamp),
            NH3 = ApplySignal(Scenario.NH3, SignalProfile.NH3RatePerMinute, SignalProfile.NH3StepDelta, timestamp),
            WindSpeed = ApplySignal(Scenario.WindSpeed, SignalProfile.WindSpeedRatePerMinute, SignalProfile.WindSpeedStepDelta, timestamp),
            Pressure = ApplySignal(Scenario.Pressure, SignalProfile.PressureRatePerMinute, SignalProfile.PressureStepDelta, timestamp),
            IsDaytime = Scenario.IsDaytime,
            HeatingActive = Scenario.HeatingActive,
            AllowDehumidification = Scenario.AllowDehumidification,
            AllowLongitudinalVentilation = Scenario.AllowLongitudinalVentilation,
            WetCurtainActive = Scenario.WetCurtainActive
        };

    public void Update(
        EnvironmentControlScenario scenario,
        EnvironmentSimulationSignalProfile? signalProfile = null,
        DateTimeOffset? anchorTime = null)
    {
        Scenario = scenario;
        SignalProfile = signalProfile ?? SignalProfile;
        AnchorTime = anchorTime ?? AnchorTime;
    }

    private double ElapsedMinutes(DateTimeOffset timestamp) =>
        (timestamp - AnchorTime).TotalMinutes;

    private double? ApplySignal(double? baseValue, double ratePerMinute, double stepDelta, DateTimeOffset timestamp) =>
        baseValue is null
            ? null
            : baseValue + (ElapsedMinutes(timestamp) * ratePerMinute) + ResolveStepDelta(stepDelta, timestamp);

    private int? ApplySignal(int? baseValue, double ratePerMinute, double stepDelta, DateTimeOffset timestamp) =>
        baseValue is null
            ? null
            : (int)Math.Round(baseValue.Value + (ElapsedMinutes(timestamp) * ratePerMinute) + ResolveStepDelta(stepDelta, timestamp), MidpointRounding.AwayFromZero);

    private double ResolveStepDelta(double stepDelta, DateTimeOffset timestamp)
    {
        if (SignalProfile.StepAfterSeconds is null
            || SignalProfile.StepAfterSeconds.Value < 0
            || timestamp < AnchorTime.AddSeconds(SignalProfile.StepAfterSeconds.Value))
        {
            return 0;
        }

        return stepDelta;
    }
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
    public required ScenarioEnvironmentInputSource InputSource { get; init; }
    public required IControlCommandScheduler CommandScheduler { get; init; }
    public required EnvironmentSimulationOptions Options { get; set; }
    public EnvironmentSimulationStatus Status { get; set; } = EnvironmentSimulationStatus.Stopped;
    public EnvironmentControlState CurrentState { get; set; } = EnvironmentControlState.Empty;
    public EnvironmentControlInputFrame? LastInputFrame { get; set; }
    public EnvironmentControlTickResult? LastTickResult { get; set; }
    public ControlCommandScheduleState CommandScheduleState { get; set; } = ControlCommandScheduleState.Empty;
    public List<ControlCommand> DispatchedCommands { get; } = [];
    public List<EnvironmentControlTickResult> TickHistory { get; } = [];

    public void Reset(EnvironmentControlScenario scenario, DateTimeOffset? startTime = null)
    {
        InputSource.Update(scenario);
        TimeSource.Set(startTime ?? Options.StartTime);
        Status = EnvironmentSimulationStatus.Stopped;
        CurrentState = EnvironmentControlState.Empty;
        LastInputFrame = null;
        LastTickResult = null;
        CommandScheduleState = ControlCommandScheduleState.Empty;
        DispatchedCommands.Clear();
        TickHistory.Clear();
    }
}
