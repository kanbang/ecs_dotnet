namespace Awing.EnvironmentControl.Domain.Models;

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

public sealed class ScenarioEnvironmentInputSource(EnvironmentControlScenario scenario) : IEnvironmentInputSource
{
    public EnvironmentControlScenario Scenario { get; private set; } = scenario;

    public EnvironmentControlInputFrame CreateInputFrame(DateTimeOffset timestamp) =>
        new()
        {
            Timestamp = timestamp,
            DayAge = Scenario.OverrideDayAge,
            CurrentQuantity = Scenario.OverrideCurrentQuantity,
            IndoorAvgTemp = Scenario.IndoorAverageTemperature,
            OutdoorTemp = Scenario.OutdoorTemperature,
            Humidity = Scenario.IndoorHumidity,
            CO2 = Scenario.CO2,
            NH3 = Scenario.NH3,
            WindSpeed = Scenario.WindSpeed,
            Pressure = Scenario.Pressure,
            IsDaytime = Scenario.IsDaytime,
            HeatingActive = Scenario.HeatingActive,
            AllowDehumidification = Scenario.AllowDehumidification,
            AllowLongitudinalVentilation = Scenario.AllowLongitudinalVentilation,
            WetCurtainActive = Scenario.WetCurtainActive
        };

    public void Update(EnvironmentControlScenario scenario) => Scenario = scenario;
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
    public required EnvironmentSimulationOptions Options { get; set; }
    public EnvironmentSimulationStatus Status { get; set; } = EnvironmentSimulationStatus.Stopped;
    public EnvironmentControlState CurrentState { get; set; } = EnvironmentControlState.Empty;
    public EnvironmentControlInputFrame? LastInputFrame { get; set; }
    public EnvironmentControlTickResult? LastTickResult { get; set; }
    public List<EnvironmentControlTickResult> TickHistory { get; } = [];

    public void Reset(EnvironmentControlScenario scenario, DateTimeOffset? startTime = null)
    {
        InputSource.Update(scenario);
        TimeSource.Set(startTime ?? Options.StartTime);
        Status = EnvironmentSimulationStatus.Stopped;
        CurrentState = EnvironmentControlState.Empty;
        LastInputFrame = null;
        LastTickResult = null;
        TickHistory.Clear();
    }
}
