using Awing.EnvironmentControl.Domain.Configurations;

namespace Awing.EnvironmentControl.Domain.Runtime.Models;

/// <summary>
/// 高层运行宿主的技术参数。
/// 它控制 Tick 频率、命令调度精度以及规划相关参数。
/// </summary>
public sealed class EnvironmentControlRunnerOptions
{
    /// <summary>
    /// 控制器执行一次 Tick 的周期。
    /// </summary>
    public TimeSpan TickInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// 命令调度器轮询系统时钟的频率。
    /// </summary>
    public TimeSpan DispatchInterval { get; init; } = TimeSpan.FromMilliseconds(100);

    public int PlanningCycleCount { get; init; } = 5;

    public TimeSpan FreezeLeadTime { get; init; } = TimeSpan.FromSeconds(15);

    public TimeSpan AirInletLeadTime { get; init; } = TimeSpan.FromSeconds(5);

    public DayAgeSelectionMode CurveSelectionMode { get; init; } = DayAgeSelectionMode.LinearInterpolation;

    /// <summary>
    /// 转换成底层规划器可直接使用的参数对象。
    /// </summary>
    public EnvironmentControlPlannerOptions ToPlannerOptions() =>
        new()
        {
            PlanningCycleCount = PlanningCycleCount,
            FreezeLeadTime = FreezeLeadTime,
            AirInletLeadTime = AirInletLeadTime,
            CurveSelectionMode = CurveSelectionMode
        };
}
