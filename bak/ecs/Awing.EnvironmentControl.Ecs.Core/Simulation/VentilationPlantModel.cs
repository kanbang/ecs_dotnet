using Awing.EnvironmentControl.Ecs.Core.Models;

namespace Awing.EnvironmentControl.Ecs.Core.Simulation;

internal sealed class VentilationPlantModel
{
    public double IndoorTemperature { get; private set; }
    public double Humidity { get; private set; }
    public int Co2 { get; private set; }
    public int Nh3 { get; private set; }
    public double Pressure { get; private set; }

    public VentilationPlantModel(
        double indoorTemperature,
        double humidity,
        int co2,
        int nh3,
        double pressure)
    {
        IndoorTemperature = indoorTemperature;
        Humidity = humidity;
        Co2 = co2;
        Nh3 = nh3;
        Pressure = pressure;
    }

    public void Advance(
        TimeSpan step,
        EcsTickResult tick,
        double outdoorTemperature,
        double outdoorHumidity,
        double birdHeatGain,
        double moistureGain,
        double co2Gain,
        double nh3Gain,
        double solarGain)
    {
        var seconds = step.TotalSeconds;
        var ventilation = Math.Max(0, tick.PlannedAirVolume);
        var maxReference = Math.Max(ventilation, tick.MaxAirVolumeLimit <= 0 ? 60000 : tick.MaxAirVolumeLimit);
        var ventilationRatio = maxReference <= 0 ? 0 : Math.Clamp(ventilation / maxReference, 0, 1.4);
        var inletOpeningRatio = Math.Clamp(tick.CurrentCycle.AirInletOpeningPercent / 100d, 0, 1);
        var frequencyRatio = Math.Clamp(tick.CurrentCycle.VariableFanFrequency / 50d, 0, 1.2);

        var thermalPull = ((outdoorTemperature - IndoorTemperature) * (0.01 + (ventilationRatio * 0.08))) * seconds / 60d;
        var heatBuildUp = (birdHeatGain + solarGain - (ventilationRatio * 1.7) - (frequencyRatio * 0.5)) * seconds / 60d;
        IndoorTemperature = Math.Clamp(IndoorTemperature + thermalPull + heatBuildUp, -10, 45);

        var humidityDrift = ((outdoorHumidity - Humidity) * (0.008 + (ventilationRatio * 0.055))) * seconds / 60d;
        var humidityBuildUp = (moistureGain - (ventilationRatio * 1.0)) * seconds / 60d;
        Humidity = Math.Clamp(Humidity + humidityDrift + humidityBuildUp, 30, 95);

        var co2Delta = ((420 - Co2) * (0.01 + (ventilationRatio * 0.09))) + (co2Gain * seconds / 60d);
        Co2 = (int)Math.Clamp(Co2 + co2Delta, 350, 9000);

        var nh3Delta = ((0 - Nh3) * (0.006 + (ventilationRatio * 0.05))) + (nh3Gain * seconds / 60d);
        Nh3 = (int)Math.Clamp(Nh3 + nh3Delta, 0, 100);

        var pressureResponse = ((tick.TargetPressure + (ventilationRatio * 8) - (inletOpeningRatio * 10)) - Pressure) * 0.4;
        Pressure = Math.Clamp(Pressure + pressureResponse, 0, 60);
    }
}
