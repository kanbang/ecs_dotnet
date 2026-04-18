namespace Awing.EnvironmentControl.Domain.Models;

public sealed class EnvironmentControlScenario
{
    public int? OverrideDayAge { get; init; }
    public int? OverrideCurrentQuantity { get; init; }
    public double? OutdoorTemperature { get; init; }
    public double? IndoorAverageTemperature { get; init; }
    public double? IndoorHumidity { get; init; }
    public int? CO2 { get; init; }
    public int? NH3 { get; init; }
    public double? WindSpeed { get; init; }
    public double? Pressure { get; init; }
    public bool IsDaytime { get; init; }
    public bool HeatingActive { get; init; }
    public bool AllowDehumidification { get; init; }
    public bool AllowLongitudinalVentilation { get; init; }
    public bool WetCurtainActive { get; init; }

    public int EffectiveDayAge(EnvironmentControlConfiguration configuration) =>
        OverrideDayAge ?? configuration.Breeding.DayAge;

    public int EffectiveCurrentQuantity(EnvironmentControlConfiguration configuration) =>
        OverrideCurrentQuantity ?? configuration.Breeding.CurrentQuantity;

    public EnvironmentControlSnapshot ToSnapshot(
        EnvironmentControlConfiguration configuration,
        DateTimeOffset? timestamp = null) =>
        new()
        {
            Timestamp = timestamp ?? DateTimeOffset.Now,
            DayAge = EffectiveDayAge(configuration),
            CurrentQuantity = EffectiveCurrentQuantity(configuration),
            IndoorAvgTemp = IndoorAverageTemperature,
            OutdoorTemp = OutdoorTemperature,
            Humidity = IndoorHumidity,
            CO2 = CO2,
            NH3 = NH3,
            WindSpeed = WindSpeed,
            Pressure = Pressure,
            IsDaytime = IsDaytime,
            HeatingActive = HeatingActive,
            AllowDehumidification = AllowDehumidification,
            AllowLongitudinalVentilation = AllowLongitudinalVentilation,
            WetCurtainActive = WetCurtainActive
        };
}

public static class EnvironmentControlScenarioFactory
{
    public static EnvironmentControlScenario CreateDefault(EnvironmentControlConfiguration configuration) =>
        new()
        {
            OverrideDayAge = configuration.Breeding.DayAge,
            OverrideCurrentQuantity = configuration.Breeding.CurrentQuantity,
            OutdoorTemperature = 20,
            IndoorAverageTemperature = 25,
            IndoorHumidity = 70,
            CO2 = 100,
            NH3 = 0,
            WindSpeed = null,
            Pressure = 0,
            IsDaytime = true,
            HeatingActive = false,
            AllowDehumidification = true,
            AllowLongitudinalVentilation = true,
            WetCurtainActive = false
        };
}
