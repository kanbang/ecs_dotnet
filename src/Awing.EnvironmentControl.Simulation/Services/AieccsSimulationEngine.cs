using Awing.EnvironmentControl.Domain.AIECCS.Abstractions;
using Awing.EnvironmentControl.Domain.AIECCS.Models;
using Awing.EnvironmentControl.Simulation.Models;

namespace Awing.EnvironmentControl.Simulation.Services;

public sealed class AieccsSimulationEngine
{
    private readonly IAieccsCycleEngine _engine;

    public AieccsSimulationEngine(IAieccsCycleEngine engine)
    {
        _engine = engine;
    }

    public AieccsCycleResult Step(EnvironmentSimulationSession session)
    {
        var input = session.InputSource.CreateInputFrame(session.TimeSource.CurrentTime);
        var cycleInput = MapToAieccsInput(input, session.AieccsState.CurrentState, session.AieccsControlParameters);
        var result = _engine.RunCycle(cycleInput, session.AieccsState.CurrentState);

        session.AieccsState.CurrentState = result.NextState;
        session.AieccsState.LastResult = result;
        session.AieccsState.History.Add(result);

        while (session.AieccsState.History.Count > session.Options.MaxHistoryEntries)
        {
            session.AieccsState.History.RemoveAt(0);
        }

        session.TimeSource.Advance(session.Options.SimulationStep);
        return result;
    }

    private static AieccsCycleInput MapToAieccsInput(
        Domain.Runtime.Models.EnvironmentControlInput input,
        AieccsCycleState previousState,
        AieccsControlParameters controlParameters)
    {
        var inheritedAirflow = previousState.LastDecision?.FanCommands.Count(command => command.ShouldRun) ?? 0;

        return new AieccsCycleInput(
            Timestamp: input.Timestamp,
            Sensors: new SensorSnapshot(
                IndoorTemperatureC: input.IndoorAvgTemp,
                IndoorHumidityPercent: input.Humidity,
                OutdoorTemperatureC: input.OutdoorTemp,
                OutdoorHumidityPercent: null,
                StaticPressurePa: input.Pressure,
                AirSpeedMetersPerSecond: input.WindSpeed,
                AmmoniaPpm: input.NH3,
                CarbonDioxidePpm: input.CO2),
            Equipment: new EquipmentStatusSnapshot(
                Fans:
                [
                    new FanStatusSnapshot("Fan-1", inheritedAirflow >= 1, inheritedAirflow >= 1 ? 50 : 0, null),
                    new FanStatusSnapshot("Fan-2", inheritedAirflow >= 2, inheritedAirflow >= 2 ? 50 : 0, null),
                    new FanStatusSnapshot("Fan-3", inheritedAirflow >= 3, inheritedAirflow >= 3 ? 50 : 0, null)
                ],
                Inlets:
                [
                    new InletStatusSnapshot("Inlet-1", 0)
                ],
                HeatingEnabled: input.HeatingActive,
                CoolingEnabled: input.WetCurtainActive,
                WetPadEnabled: input.WetCurtainActive),
            Flock: new FlockSnapshot(
                DayAge: input.DayAge ?? 0,
                Quantity: input.CurrentQuantity ?? 0,
                AverageWeightKg: null),
            ControlParameters: controlParameters);
    }
}
