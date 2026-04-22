using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 规划态统一接口。
/// 面向“离线分析 / 审阅 / 预规划”场景，输入当前快照与可选历史状态，返回完整规划结果。
/// </summary>
public interface IEnvironmentControlPlanner
{
    /// <summary>
    /// 基于当前快照执行一次规划，不推进运行态时钟。
    /// 返回 Context/Decision/CandidatePlan/PublishedPlan 以及可供下一拍复用的 NextState。
    /// </summary>
    VentilationPlanningResult Plan(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState? currentState = null,
        VentilationPlan? currentPlan = null,
        EnvironmentControlPlannerOptions? options = null);

    /// <summary>
    /// 使用 Scenario 构造快照后执行一次规划。
    /// </summary>
    VentilationPlanningResult Plan(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlScenario scenario,
        VentilationControlState? currentState = null,
        VentilationPlan? currentPlan = null,
        EnvironmentControlPlannerOptions? options = null);
}
