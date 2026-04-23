using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 环控高层运行入口。
/// 它负责把低频 Tick 规划和高频命令派发封装成一个可启动/停止的宿主。
/// </summary>
public interface IEnvironmentControlRunner
{
    /// <summary>
    /// 规划线程每完成一次 Tick 后触发。
    /// </summary>
    event Action<EnvironmentControlTickResult>? TickCompleted;

    /// <summary>
    /// 调度线程派发出到期命令时触发。
    /// </summary>
    event Action<IReadOnlyList<ControlCommand>>? CommandsDispatched;

    /// <summary>
    /// 后台线程发生未处理异常时触发。
    /// </summary>
    event Action<Exception>? Faulted;

    /// <summary>
    /// 当前运行器是否处于启动状态。
    /// </summary>
    bool IsRunning { get; }

    /// <summary>
    /// 启动实时运行循环。
    /// </summary>
    void Start(
        EnvironmentControlConfiguration configuration,
        IEnvironmentControlInputSource inputSource,
        EnvironmentControlRunnerOptions? options = null);

    /// <summary>
    /// 停止实时运行循环。
    /// </summary>
    void Stop();
}
