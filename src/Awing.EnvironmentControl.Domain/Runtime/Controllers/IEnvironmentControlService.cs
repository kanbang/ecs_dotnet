using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 统一的单次环控服务入口。
/// 无论是实时 Tick 还是离线规划，都复用同一条控制主链。
/// </summary>
public interface IEnvironmentControlService
{
    /// <summary>
    /// 执行一次运行态控制 Tick。
    /// 返回本拍对外结果以及下一拍继续使用的运行态。
    /// </summary>
    EnvironmentControlTickResult Tick(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput input,
        EnvironmentControlState state,
        EnvironmentControlPlannerOptions? options = null);

    /// <summary>
    /// 基于当前快照执行一次规划。
    /// 返回完整规划结果以及下一拍可复用的规划态。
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
