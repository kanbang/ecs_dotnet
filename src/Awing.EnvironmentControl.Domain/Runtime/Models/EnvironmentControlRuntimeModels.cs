using Awing.EnvironmentControl.Domain.Configurations;

namespace Awing.EnvironmentControl.Domain.Runtime.Models;

/// <summary>
/// 面向测试、工作台和离线分析的高层场景输入。
/// 它比运行态输入更接近“用户设定场景”，可在转成 Snapshot 前补齐默认日龄和存栏。
/// </summary>
public sealed class EnvironmentControlScenario
{
    public DateTimeOffset? BatchStartTime { get; init; }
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

    /// <summary>
    /// 解析当前场景实际使用的日龄。
    /// 优先级为：显式覆盖值 -> 批次起始时间推导 -> 配置默认值。
    /// </summary>
    public int EffectiveDayAge(EnvironmentControlConfiguration configuration, DateTimeOffset? atTime = null)
    {
        if (OverrideDayAge is not null)
        {
            return OverrideDayAge.Value;
        }

        if (BatchStartTime is not null)
        {
            var timestamp = atTime ?? DateTimeOffset.Now;
            var elapsedDays = (timestamp.Date - BatchStartTime.Value.Date).TotalDays;
            return Math.Max(1, (int)Math.Floor(elapsedDays) + 1);
        }

        return configuration.Breeding.DayAge;
    }

    /// <summary>
    /// 解析当前场景实际使用的存栏。
    /// </summary>
    public int EffectiveCurrentQuantity(EnvironmentControlConfiguration configuration) =>
        OverrideCurrentQuantity ?? configuration.Breeding.CurrentQuantity;

    /// <summary>
    /// 把高层场景对象压平为决策层使用的 Snapshot。
    /// 这一步会把日龄和存栏解析成最终值。
    /// </summary>
    public EnvironmentControlSnapshot ToSnapshot(
        EnvironmentControlConfiguration configuration,
        DateTimeOffset? timestamp = null) =>
        new()
        {
            Timestamp = timestamp ?? DateTimeOffset.Now,
            BatchStartTime = BatchStartTime,
            DayAge = EffectiveDayAge(configuration, timestamp ?? DateTimeOffset.Now),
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

/// <summary>
/// 默认场景工厂。
/// 主要供工作台、对照器和分析服务快速创建一份“可运行”的初始输入。
/// </summary>
public static class EnvironmentControlScenarioFactory
{
    public static EnvironmentControlScenario CreateDefault(EnvironmentControlConfiguration configuration) =>
        new()
        {
            BatchStartTime = DateTimeOffset.Now.AddDays(-(configuration.Breeding.DayAge - 1)),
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
