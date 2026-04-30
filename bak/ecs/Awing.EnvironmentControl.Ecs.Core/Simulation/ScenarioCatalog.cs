using Awing.EnvironmentControl.Ecs.Core.Models;

namespace Awing.EnvironmentControl.Ecs.Core.Simulation;

public static class ScenarioCatalog
{
    public static IReadOnlyList<EcsScenarioDefinition> CreateDefaults() =>
        new[]
        {
            new EcsScenarioDefinition
            {
                Id = "heat-wave",
                Name = "夏季热浪升温",
                Description = "室外温度持续抬升，观察系统从最小/过渡通风向高风量响应的过程。",
                Duration = TimeSpan.FromHours(3),
                InitialIndoorTemperature = 27,
                InitialHumidity = 72,
                InitialCo2 = 2200,
                OutdoorTemperature = elapsed => 24 + (6 * Math.Sin((elapsed.TotalMinutes / 180d) * Math.PI / 2d)),
                BirdHeatGain = elapsed => 0.9 + (elapsed.TotalHours * 0.25),
                MoistureGain = _ => 0.45,
                Co2Gain = _ => 60,
                SolarGain = elapsed => Math.Max(0, Math.Sin((elapsed.TotalMinutes / 180d) * Math.PI)) * 1.8
            },
            new EcsScenarioDefinition
            {
                Id = "cold-shock",
                Name = "冷空气突袭",
                Description = "前半段稳定，后半段室外骤降并伴随较强冷却，验证降风保护与平滑策略。",
                Duration = TimeSpan.FromHours(2),
                InitialIndoorTemperature = 29,
                InitialHumidity = 68,
                InitialCo2 = 2000,
                OutdoorTemperature = elapsed => elapsed < TimeSpan.FromMinutes(50) ? 16 : 6,
                BirdHeatGain = _ => 0.8,
                MoistureGain = _ => 0.35,
                Co2Gain = _ => 48,
                SolarGain = _ => 0.2,
                AllowLongitudinalVentilation = false
            },
            new EcsScenarioDefinition
            {
                Id = "gas-burst",
                Name = "高气体应激",
                Description = "温度相对平稳，但 CO2/NH3 负荷抬升，验证气体主导增风。",
                Duration = TimeSpan.FromHours(2),
                InitialIndoorTemperature = 24.5,
                InitialHumidity = 73,
                InitialCo2 = 2600,
                InitialNh3 = 8,
                OutdoorTemperature = _ => 19,
                BirdHeatGain = _ => 0.65,
                MoistureGain = _ => 0.55,
                Co2Gain = elapsed => elapsed < TimeSpan.FromMinutes(40) ? 55 : 105,
                Nh3Gain = elapsed => elapsed < TimeSpan.FromMinutes(40) ? 0.4 : 1.1
            }
        };
}
