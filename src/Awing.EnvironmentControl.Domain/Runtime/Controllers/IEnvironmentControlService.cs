using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Execution;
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
        ControlCommandExecutionSnapshot? executionSnapshot = null,
        EnvironmentControlPlannerOptions? options = null);

    /// <summary>
    /// 基于当前输入执行一次规划。
    /// 返回完整规划结果以及下一拍可复用的规划态。
    /// </summary>
    VentilationPlanningResult Plan(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput input,
        VentilationControlState? currentState = null,
        VentilationPlan? currentPlan = null,
        ControlCommandExecutionSnapshot? executionSnapshot = null,
        EnvironmentControlPlannerOptions? options = null);
}
