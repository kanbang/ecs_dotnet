using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 规划态统一接口。
/// 面向离线分析、审阅和预规划场景，输入当前快照与可选历史状态，返回完整规划结果。
/// </summary>
public interface IEnvironmentControlPlanner
{
    /// <summary>
    /// 基于当前快照执行一次规划，不推进运行态时钟。
    /// </summary>
    VentilationPlanningResult Plan(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput input,
        VentilationControlState? currentState = null,
        VentilationPlan? currentPlan = null,
        EnvironmentControlPlannerOptions? options = null);

    /// <summary>
    /// 兼容旧的高层场景输入。
    /// 新调用方应直接传入 <see cref="EnvironmentControlInput"/>。
    /// </summary>
#pragma warning disable CS0618
    VentilationPlanningResult Plan(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlScenario scenario,
        VentilationControlState? currentState = null,
        VentilationPlan? currentPlan = null,
        EnvironmentControlPlannerOptions? options = null);
#pragma warning restore CS0618
}
