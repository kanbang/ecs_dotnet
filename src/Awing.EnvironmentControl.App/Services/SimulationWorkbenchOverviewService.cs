using System.Globalization;
using Awing.EnvironmentControl.App.ViewModels;
using Awing.EnvironmentControl.Domain.AIECCS.Models;
using Awing.EnvironmentControl.Domain.Runtime.Execution;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.App.Services;

public sealed class SimulationWorkbenchOverviewService
{
    public IReadOnlyList<SimulationKeyValueRowViewModel> BuildSummaryRows(
        EnvironmentControlTickResult? tick,
        DateTimeOffset now,
        DateTimeOffset executionNow,
        SimulationSessionSummaryContext context)
    {
        var pendingCommands = context.Commands
            .Where(item => item.State == ControlCommandLifecycleState.Planned)
            .OrderBy(item => item.Command.Timestamp)
            .ThenBy(item => item.Command.EquipmentType)
            .ThenBy(item => item.Command.EquipmentId, StringComparer.Ordinal)
            .ToList();
        var remainingCommands = pendingCommands.Count;
        var nextCommand = pendingCommands.FirstOrDefault()?.Command;

        var rows = new List<SimulationKeyValueRowViewModel>
        {
            new("模拟时间", now.ToString("yyyy-MM-dd HH:mm:ss")),
            new("执行时钟", executionNow.ToString("yyyy-MM-dd HH:mm:ss.fff")),
            new("状态", context.Status)
        };

        if (tick is null)
        {
            rows.Add(new("说明", "当前还没有生成 Tick，可以先单步推进或启动模拟。"));
            rows.Add(new("待执行命令", remainingCommands.ToString(CultureInfo.InvariantCulture)));
            rows.Add(new("动态漂移", context.SignalSummary));
            AppendAieccsRows(rows, context.LastAieccsResult);
            return rows;
        }

        var cycle = tick.CurrentCycle;
        rows.AddRange(
        [
            new("目标温度", FormatNumber(tick.Context.TargetTemperature)),
            new("舒适温度", FormatNumber(tick.Context.ComfortTemperature)),
            new("纵向启动温度", FormatNumber(tick.Context.StartLongWindTemperature)),
            new("期望模式", FormatModeName(tick.DesiredMode)),
            new("实际模式", FormatModeName(tick.Mode)),
            new("请求档位", tick.RequestedLevel ?? "-"),
            new("执行档位", tick.Level ?? "-"),
            new("执行阶段", FormatExecutionPhase(tick.ExecutionPhase)),
            new("理论需求", FormatNumber(tick.RawDemandAirVolume)),
            new("约束后需求", FormatNumber(tick.ConstrainedDemandAirVolume)),
            new("采纳需求", FormatNumber(tick.SelectedDemandAirVolume)),
            new("执行风量", FormatNumber(tick.ExecutedAirVolume)),
            new("计划风量", FormatNumber(tick.PlannedAirVolume)),
            new("当前周期", cycle is null ? "-" : $"#{cycle.CycleSequence} {cycle.StartTime:HH:mm:ss}-{cycle.EndTime:HH:mm:ss}"),
            new("周期内调整", cycle is null ? "-" : FormatCycleAdjustment(cycle)),
            new("冻结提前量", $"{tick.StateAfter.FreezeLeadTime.TotalSeconds:0}s"),
            new("风窗开度", cycle is null ? "-" : $"{cycle.AirInletOpeningPercent:0.##}%"),
            new("变频频率", cycle is null ? "-" : $"{cycle.VariableFanFrequency} Hz"),
            new("过渡最小风量", FormatNumber(tick.Context.TransitionalMinAirVolume)),
            new("过渡最大风量", FormatNumber(tick.Context.TransitionalMaxAirVolume)),
            new("最小通风基准", FormatNumber(tick.Context.MinimumVentilationBase)),
            new("延时状态", DescribeTransitionDelay(tick)),
            new("待执行命令", remainingCommands.ToString(CultureInfo.InvariantCulture)),
            new("下条指令", nextCommand is null ? "-" : $"{nextCommand.Timestamp:HH:mm:ss.fff} {SimulationInstructionLogService.FormatCommandLabel(nextCommand)}"),
            new("已显示指令", context.DispatchedCommandCount.ToString(CultureInfo.InvariantCulture)),
            new("动态漂移", context.SignalSummary),
            new("原因", tick.Reason ?? "-")
        ]);

        AppendAieccsRows(rows, context.LastAieccsResult);
        return rows;
    }

    public IReadOnlyList<SimulationEventRowViewModel> BuildEventRows(IReadOnlyList<EnvironmentControlTickResult> history) =>
        history
            .SelectMany(item => item.Events)
            .OrderByDescending(item => item.Timestamp)
            .Take(40)
            .Select(item => new SimulationEventRowViewModel(
                item.Timestamp.ToString("HH:mm:ss"),
                item.Type.ToString(),
                item.Label ?? "-",
                item.Details ?? "-"))
            .ToList();

    public IReadOnlyList<SimulationSampleRowViewModel> BuildSampleRows(
        IReadOnlyList<EnvironmentControlTickResult> history,
        DateTimeOffset sessionStartTime) =>
        history
            .OrderByDescending(item => item.Timestamp)
            .Select(item =>
            {
                var cycle = item.CurrentCycle;
                var elapsed = item.Timestamp - sessionStartTime;
                return new SimulationSampleRowViewModel(
                    item.Timestamp,
                    item.Timestamp.ToString("HH:mm:ss"),
                    $"{Math.Max(0, elapsed.TotalMinutes):0.0} min",
                    FormatModeName(item.Mode),
                    item.Level ?? "-",
                    item.RequestedLevel ?? "-",
                    FormatExecutionPhase(item.ExecutionPhase),
                    $"{FormatNumber(item.InputFrame.IndoorAvgTemp)} °C",
                    item.PlannedAirVolume is null ? "-" : $"{item.PlannedAirVolume.Value:0.##}",
                    cycle is null ? "-" : FormatCycleAdjustment(cycle),
                    cycle is null ? "-" : $"#{cycle.CycleSequence} {cycle.StartTime:HH:mm:ss}-{cycle.EndTime:HH:mm:ss}",
                    item.Reason ?? "-",
                    item);
            })
            .ToList();

    public SimulationSelectedSampleDetails BuildSelectedSampleDetails(EnvironmentControlTickResult? tick)
    {
        if (tick is null)
        {
            return SimulationSelectedSampleDetails.Empty;
        }

        var cycle = tick.CurrentCycle;
        return new SimulationSelectedSampleDetails(
            cycle is null
                ? $"采样 {tick.Timestamp:HH:mm:ss} | 模式 {FormatModeName(tick.Mode)} | 档位 {tick.Level ?? "-"}"
                : $"采样 {tick.Timestamp:HH:mm:ss} | 模式 {FormatModeName(cycle.Mode)} | 执行档位 {cycle.Level ?? "-"} | 请求档位 {tick.RequestedLevel ?? "-"} | 周期 #{cycle.CycleSequence}",
            tick.Reason ?? "当前样本没有额外原因说明。",
            cycle is null
                ? "当前样本没有周期信息。"
                : cycle.WasAdjustedInCycle
                    ? $"周期内调整：{cycle.InCycleAdjustmentSummary ?? "已动态改写当前周期。"}"
                    : "当前样本没有周期内调整。");
    }

    public static string FormatModeName(VentilationMode mode) =>
        mode switch
        {
            VentilationMode.MiniVentilation => "最小",
            VentilationMode.TransitionalVentilation => "过渡",
            VentilationMode.LongitudinalVentilation => "纵向",
            _ => mode.ToString()
        };

    public static string FormatExecutionPhase(VentilationExecutionPhase phase) =>
        phase switch
        {
            VentilationExecutionPhase.Holding => "保持",
            VentilationExecutionPhase.Upgrading => "增风",
            VentilationExecutionPhase.Downgrading => "减风",
            VentilationExecutionPhase.Stabilizing => "稳定",
            _ => phase.ToString()
        };

    public static string FormatCycleAdjustment(VentilationCyclePlan cycle) =>
        cycle.WasAdjustedInCycle
            ? cycle.InCycleAdjustmentSummary ?? "已调整"
            : "未调整";

    private static string DescribeTransitionDelay(EnvironmentControlTickResult tick)
    {
        if (tick.DesiredMode == tick.Mode && string.Equals(tick.RequestedLevel, tick.Level, StringComparison.Ordinal))
        {
            return "无";
        }

        return tick.DesiredMode != tick.Mode
            ? $"跨模式延时：{FormatModeName(tick.DesiredMode)} -> {FormatModeName(tick.Mode)}"
            : $"档位延时：{tick.RequestedLevel ?? "-"} -> {tick.Level ?? "-"}";
    }

    private static string FormatNumber(double? value) => value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-";

    private static void AppendAieccsRows(
        ICollection<SimulationKeyValueRowViewModel> rows,
        AieccsCycleResult? result)
    {
        if (result is null)
        {
            rows.Add(new SimulationKeyValueRowViewModel("AIECCS", "尚未运行"));
            return;
        }

        rows.Add(new SimulationKeyValueRowViewModel("AIECCS模式", result.SafetyDecision.Decision.Mode));
        rows.Add(new SimulationKeyValueRowViewModel("AIECCS体感温度", FormatNumber(result.PerceivedTemperature.ValueC)));
        rows.Add(new SimulationKeyValueRowViewModel("AIECCS目标风量", FormatNumber(result.CoordinatedDemand.Ventilation.TargetAirflowCubicMetersPerHour)));
        rows.Add(new SimulationKeyValueRowViewModel("AIECCS冷却需求kW", FormatNumber(result.CoordinatedDemand.Cooling.TargetCoolingPowerKw)));
        rows.Add(new SimulationKeyValueRowViewModel("AIECCS漏风率L_f", FormatNumber(result.DynamicParameterEstimates.GetValueOrDefault("L_f")?.Value)));
        rows.Add(new SimulationKeyValueRowViewModel("AIECCS流量系数C_d", FormatNumber(result.DynamicParameterEstimates.GetValueOrDefault("C_d")?.Value)));
        rows.Add(new SimulationKeyValueRowViewModel("AIECCS产湿系数M", FormatNumber(result.DynamicParameterEstimates.GetValueOrDefault("MoistureProductionCoefficient")?.Value)));
        rows.Add(new SimulationKeyValueRowViewModel("AIECCS湿帘效率η", FormatNumber(result.DynamicParameterEstimates.GetValueOrDefault("WetPadEfficiency")?.Value)));
        rows.Add(new SimulationKeyValueRowViewModel("AIECCS候选数", result.Candidates.Count.ToString(CultureInfo.InvariantCulture)));
        rows.Add(new SimulationKeyValueRowViewModel("AIECCS安全裁决", result.SafetyDecision.Approved ? "已批准" : "已拒绝"));
    }
}

public sealed record SimulationSessionSummaryContext(
    string Status,
    IReadOnlyList<ScheduledControlCommand> Commands,
    int CommandCount,
    int DispatchedCommandCount,
    string SignalSummary,
    AieccsCycleResult? LastAieccsResult);

public sealed record SimulationSelectedSampleDetails(
    string SelectionSummary,
    string Reason,
    string AdjustmentSummary)
{
    public static SimulationSelectedSampleDetails Empty { get; } = new(
        "还没有采样点，先单步推进或启动模拟。",
        "生成采样点后，这里会显示当前样本的控制原因。",
        "当前样本没有周期内调整。");
}
