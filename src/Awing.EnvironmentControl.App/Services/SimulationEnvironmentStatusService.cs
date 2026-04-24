using System.Globalization;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Simulation.Models;

namespace Awing.EnvironmentControl.App.Services;

public sealed class SimulationEnvironmentStatusService
{
    public SimulationEnvironmentStatusResult Build(
        EnvironmentControlTickResult? tick,
        DateTimeOffset now,
        SimulationEnvironmentInputSource inputSource)
    {
        var input = tick?.InputFrame ?? inputSource.CreateInputFrame(now);
        var environmentSummary =
            $"当前环境：舍内 {FormatNumber(input.IndoorAvgTemp)} °C | 室外 {FormatNumber(input.OutdoorTemp)} °C | 湿度 {FormatNumber(input.Humidity)} % | 负压 {FormatNumber(input.Pressure)} Pa";

        var elapsedMinutes = Math.Max(0, (now - inputSource.AnchorTime).TotalMinutes);
        var driftItems = BuildDriftEffectItems(inputSource.BaselineInput, input);
        var driftSummary = driftItems.Count == 0
            ? $"动态漂移未生效：当前按基线输入运行，锚点时间 {inputSource.AnchorTime:HH:mm:ss}。"
            : $"动态漂移已生效：距锚点 {elapsedMinutes:0.#} 分钟，{string.Join(" | ", driftItems)}";

        return new SimulationEnvironmentStatusResult(environmentSummary, driftSummary);
    }

    private static IReadOnlyList<string> BuildDriftEffectItems(
        EnvironmentControlInput baselineInput,
        EnvironmentControlInput input)
    {
        var items = new List<string>();

        AppendDrift(items, "舍内", baselineInput.IndoorAvgTemp, input.IndoorAvgTemp);
        AppendDrift(items, "室外", baselineInput.OutdoorTemp, input.OutdoorTemp);
        AppendDrift(items, "湿度", baselineInput.Humidity, input.Humidity);
        AppendDrift(items, "CO2", baselineInput.CO2, input.CO2);
        AppendDrift(items, "NH3", baselineInput.NH3, input.NH3);
        AppendDrift(items, "风速", baselineInput.WindSpeed, input.WindSpeed);
        AppendDrift(items, "负压", baselineInput.Pressure, input.Pressure);

        return items;
    }

    private static void AppendDrift(ICollection<string> target, string label, double? baseline, double? current)
    {
        if (baseline is null || current is null)
        {
            return;
        }

        var delta = current.Value - baseline.Value;
        if (Math.Abs(delta) < 0.01)
        {
            return;
        }

        target.Add($"{label} {delta:+0.##;-0.##;0}");
    }

    private static void AppendDrift(ICollection<string> target, string label, int? baseline, int? current)
    {
        if (baseline is null || current is null)
        {
            return;
        }

        var delta = current.Value - baseline.Value;
        if (delta == 0)
        {
            return;
        }

        target.Add($"{label} {delta:+#;-#;0}");
    }

    private static string FormatNumber(double? value) => value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-";
}

public sealed record SimulationEnvironmentStatusResult(
    string EnvironmentSummary,
    string DriftSummary);
