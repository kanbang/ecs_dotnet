using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 运行态控制器统一接口。
/// 给定当前输入帧、上一拍状态和规划参数，返回本拍完整的控制输出与下一拍状态。
/// </summary>
public interface IEnvironmentController
{
    /// <summary>
    /// 执行一次控制 Tick。
    /// 结果同时包含：
    /// 当前决策、已发布时间上的周期、对外命令以及可供下一拍继续使用的 StateAfter。
    /// </summary>
    EnvironmentControlTickResult Tick(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInputFrame input,
        EnvironmentControlState state,
        EnvironmentControlPlannerOptions? options = null);
}
