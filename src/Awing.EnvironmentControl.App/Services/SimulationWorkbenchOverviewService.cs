using System.Globalization;
using Awing.EnvironmentControl.App.ViewModels;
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
        var remainingCommands = Math.Max(context.CommandCount - context.NextCommandIndex, 0);
        var nextCommand = context.NextCommandIndex >= 0 && context.NextCommandIndex < context.CommandCount
            ? context.Commands[context.NextCommandIndex]
            : null;

        if (tick is null)
        {
            return
            [
                new SimulationKeyValueRowViewModel("模拟时间", now.ToString("yyyy-MM-dd HH:mm:ss")),
                new SimulationKeyValueRowViewModel("执行时钟", executionNow.ToString("yyyy-MM-dd HH:mm:ss.fff")),
                new SimulationKeyValueRowViewModel("状态", context.Status),
                new SimulationKeyValueRowViewModel("说明", "尚未生成 Tick，可以先单步推进或启动模拟。"),
                new SimulationKeyValueRowViewModel("待执行命令", remainingCommands.ToString()),
                new SimulationKeyValueRowViewModel("动态漂移", context.SignalSummary)
            ];
        }

        var cycle = tick.CurrentCycle;

        return
        [
            new SimulationKeyValueRowViewModel("模拟时间", now.ToString("yyyy-MM-dd HH:mm:ss")),
            new SimulationKeyValueRowViewModel("执行时钟", executionNow.ToString("yyyy-MM-dd HH:mm:ss.fff")),
            new SimulationKeyValueRowViewModel("状态", context.Status),
            new SimulationKeyValueRowViewModel("目标温度", FormatNumber(tick.Context.TargetTemperature)),
            new SimulationKeyValueRowViewModel("舒适温度", FormatNumber(tick.Context.ComfortTemperature)),
            new SimulationKeyValueRowViewModel("纵向启动温度", FormatNumber(tick.Context.StartLongWindTemperature)),
            new SimulationKeyValueRowViewModel("期望模式", FormatModeName(tick.DesiredMode)),
            new SimulationKeyValueRowViewModel("实际模式", FormatModeName(tick.Mode)),
            new SimulationKeyValueRowViewModel("请求档位", tick.RequestedLevel ?? "-"),
            new SimulationKeyValueRowViewModel("执行档位", tick.Level ?? "-"),
            new SimulationKeyValueRowViewModel("执行阶段", FormatExecutionPhase(tick.ExecutionPhase)),
            new SimulationKeyValueRowViewModel("需求风量", FormatNumber(tick.DemandAirVolume)),
            new SimulationKeyValueRowViewModel("计划风量", FormatNumber(tick.PlannedAirVolume)),
            new SimulationKeyValueRowViewModel("当前周期", cycle is null ? "-" : $"#{cycle.CycleSequence} {cycle.StartTime:HH:mm:ss}-{cycle.EndTime:HH:mm:ss}"),
            new SimulationKeyValueRowViewModel("周期内调整", cycle is null ? "-" : FormatCycleAdjustment(cycle)),
            new SimulationKeyValueRowViewModel("冻结提前量", $"{tick.StateAfter.FreezeLeadTime.TotalSeconds:0}s"),
            new SimulationKeyValueRowViewModel("风窗开度", cycle is null ? "-" : $"{cycle.AirInletOpeningPercent:0.##}%"),
            new SimulationKeyValueRowViewModel("变频频率", cycle is null ? "-" : $"{cycle.VariableFanFrequency} Hz"),
            new SimulationKeyValueRowViewModel("过渡最小风量", FormatNumber(tick.Context.TransitionalMinAirVolume)),
            new SimulationKeyValueRowViewModel("过渡最大风量", FormatNumber(tick.Context.TransitionalMaxAirVolume)),
            new SimulationKeyValueRowViewModel("最小通风基准", FormatNumber(tick.Context.MinimumVentilationBase)),
            new SimulationKeyValueRowViewModel("延时状态", DescribeTransitionDelay(tick)),
            new SimulationKeyValueRowViewModel("待执行命令", remainingCommands.ToString()),
            new SimulationKeyValueRowViewModel("下条指令", nextCommand is null ? "-" : $"{nextCommand.Timestamp:HH:mm:ss.fff} {SimulationInstructionLogService.FormatCommandLabel(nextCommand)}"),
            new SimulationKeyValueRowViewModel("已显示指令", context.DispatchedCommandCount.ToString()),
            new SimulationKeyValueRowViewModel("动态漂移", context.SignalSummary),
            new SimulationKeyValueRowViewModel("原因", tick.Reason ?? "-")
        ];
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
                : $"采样 {tick.Timestamp:HH:mm:ss} | 模式 {FormatModeName(cycle.Mode)} | 执行档 {cycle.Level ?? "-"} | 请求档 {tick.RequestedLevel ?? "-"} | 周期 #{cycle.CycleSequence}",
            tick.Reason ?? "当前样本没有额外原因说明。",
            cycle is null
                ? "当前样本没有周期信息。"
                : cycle.WasAdjustedInCycle
                    ? $"周期内调整：{cycle.InCycleAdjustmentSummary ?? "已动态改写当前周期"}"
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

    public static string FormatCycleAdjustment(EnvironmentControlCycle cycle) =>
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
}

public sealed record SimulationSessionSummaryContext(
    string Status,
    IReadOnlyList<ControlCommand> Commands,
    int CommandCount,
    int NextCommandIndex,
    int DispatchedCommandCount,
    string SignalSummary);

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
