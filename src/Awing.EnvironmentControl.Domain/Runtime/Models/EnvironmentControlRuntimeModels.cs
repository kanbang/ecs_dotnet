using Awing.EnvironmentControl.Domain.Configurations;

namespace Awing.EnvironmentControl.Domain.Runtime.Models;

/// <summary>
/// 默认统一输入工厂。
/// 用于新的 UI、模拟和实时接入直接构造 <see cref="EnvironmentControlInput"/>。
/// </summary>
public static class EnvironmentControlInputFactory
{
    public static EnvironmentControlInput CreateDefault(
        EnvironmentControlConfiguration configuration,
        DateTimeOffset? timestamp = null)
    {
        var resolvedTimestamp = timestamp ?? DateTimeOffset.Now;
        return new EnvironmentControlInput
        {
            Timestamp = resolvedTimestamp,
            BatchStartTime = resolvedTimestamp.AddDays(-(configuration.Breeding.DayAge - 1)),
            DayAge = configuration.Breeding.DayAge,
            CurrentQuantity = configuration.Breeding.CurrentQuantity,
            OutdoorTemp = 20,
            IndoorAvgTemp = 25,
            Humidity = 70,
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
}
