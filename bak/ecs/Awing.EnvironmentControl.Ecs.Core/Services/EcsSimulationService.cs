using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Ecs.Core.Models;
using Awing.EnvironmentControl.Ecs.Core.Simulation;

namespace Awing.EnvironmentControl.Ecs.Core.Services;

public sealed class EcsSimulationService
{
    private readonly EcsVentilationController _controller;

    public EcsSimulationService()
        : this(new EcsVentilationController())
    {
    }

    public EcsSimulationService(EcsVentilationController controller)
    {
        _controller = controller;
    }

    public EcsSimulationResult Run(
        EnvironmentControlConfiguration configuration,
        EcsScenarioDefinition scenario,
        DateTimeOffset? startTime = null)
    {
        var timestamp = startTime ?? DateTimeOffset.Now;
        var state = EcsControlState.Empty;
        var notes = new List<string>();
        var samples = new List<EcsSimulationSample>();
        var events = new List<EcsSimulationEvent>();

        var plant = new VentilationPlantModel(
            scenario.InitialIndoorTemperature,
            scenario.InitialHumidity,
            scenario.InitialCo2,
            scenario.InitialNh3,
            scenario.InitialPressure);

        for (var elapsed = TimeSpan.Zero; elapsed <= scenario.Duration; elapsed += scenario.StepInterval)
        {
            var outdoorTemperature = scenario.OutdoorTemperature(elapsed);
            var outdoorHumidity = scenario.OutdoorHumidity(elapsed);
            var input = new EcsInputSnapshot
            {
                Timestamp = timestamp + elapsed,
                DayAge = scenario.DayAgeOverride ?? configuration.Breeding.DayAge,
                CurrentQuantity = scenario.QuantityOverride ?? configuration.Breeding.CurrentQuantity,
                IndoorTemperature = plant.IndoorTemperature,
                OutdoorTemperature = outdoorTemperature,
                Humidity = plant.Humidity,
                CO2 = plant.Co2,
                NH3 = plant.Nh3,
                Pressure = plant.Pressure,
                IsDaytime = scenario.IsDaytime,
                HeatingActive = scenario.HeatingActive,
                AllowDehumidification = scenario.AllowDehumidification,
                AllowLongitudinalVentilation = scenario.AllowLongitudinalVentilation
            };

            var tick = _controller.Tick(configuration, input, state, scenario.PlannerOptions);
            state = tick.StateAfter;

            samples.Add(new EcsSimulationSample
            {
                Timestamp = input.Timestamp,
                Elapsed = elapsed,
                IndoorTemperature = plant.IndoorTemperature,
                OutdoorTemperature = outdoorTemperature,
                Humidity = plant.Humidity,
                Co2 = plant.Co2,
                Nh3 = plant.Nh3,
                Pressure = plant.Pressure,
                MinimumAirVolume = tick.MinimumAirVolume,
                TemperatureAirVolume = tick.TemperatureAirVolume,
                GasAirVolume = tick.GasAirVolume,
                HumidityAirVolume = tick.HumidityAirVolume,
                DemandAirVolume = tick.DemandAirVolume,
                SmoothAirVolume = tick.SmoothAirVolume,
                PlannedAirVolume = tick.PlannedAirVolume,
                MaxAirVolumeLimit = tick.MaxAirVolumeLimit,
                AirInletOpeningPercent = tick.CurrentCycle.AirInletOpeningPercent,
                TargetPressure = tick.TargetPressure,
                VariableFanFrequency = tick.CurrentCycle.VariableFanFrequency,
                VariableAirVolume = tick.CurrentCycle.VariableAirVolume,
                FanOpenDurationSeconds = tick.CurrentCycle.FanOpenDurationSeconds,
                AlternateRunCount = tick.CurrentCycle.AlternateRunCount,
                CycleSequence = tick.CurrentCycle.CycleSequence,
                CycleStartTime = tick.CurrentCycle.StartTime,
                CycleEndTime = tick.CurrentCycle.EndTime,
                ExecutedCycleVolume = tick.CurrentCycle.ExecutedVolume,
                RequiredCycleVolume = tick.CurrentCycle.RequiredCycleVolume,
                RemainingRequiredVolume = tick.CurrentCycle.RemainingRequiredVolume,
                RemainingOnSeconds = tick.CurrentCycle.RemainingOnSeconds,
                RequestedLevel = tick.CurrentCycle.RequestedLevelName,
                DynamicLevelAction = tick.CurrentCycle.DynamicLevelAction,
                Segments = tick.CurrentCycle.Segments,
                EquipmentStates = tick.CurrentCycle.EquipmentStates,
                Mode = ToDisplayMode(tick.Mode),
                Level = tick.LevelName,
                Reason = tick.Reason
            });

            events.AddRange(tick.Events);

            plant.Advance(
                scenario.StepInterval,
                tick,
                outdoorTemperature,
                outdoorHumidity,
                scenario.BirdHeatGain(elapsed),
                scenario.MoistureGain(elapsed),
                scenario.Co2Gain(elapsed),
                scenario.Nh3Gain(elapsed),
                scenario.SolarGain(elapsed));
        }

        notes.Add($"场景: {scenario.Name}");
        notes.Add($"样本数: {samples.Count}");
        notes.Add($"峰值温度: {samples.Max(sample => sample.IndoorTemperature):F1} ℃");
        notes.Add($"峰值计划风量: {samples.Max(sample => sample.PlannedAirVolume ?? 0):F0} m3/h");
        notes.Add($"峰值需求风量: {samples.Max(sample => sample.DemandAirVolume ?? 0):F0} m3/h");

        return new EcsSimulationResult
        {
            ScenarioName = scenario.Name,
            StartedAt = timestamp,
            Samples = samples,
            Events = events
                .GroupBy(item => $"{item.Timestamp:O}|{item.Type}|{item.Label}|{item.Details}")
                .Select(group => group.First())
                .OrderBy(item => item.Timestamp)
                .ToList(),
            Notes = notes
        };
    }

    private static string ToDisplayMode(EcsVentilationMode mode) => mode switch
    {
        EcsVentilationMode.Mini => "最小通风",
        EcsVentilationMode.Transition => "过渡通风",
        EcsVentilationMode.Tunnel => "纵向通风",
        _ => mode.ToString()
    };
}
