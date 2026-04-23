using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 环控高层运行入口。
/// 调用方无需再自行维护 Tick 线程、调度线程和跨拍状态，
/// 只需要提供输入源并订阅结果事件。
/// </summary>
public interface IEnvironmentControlRunner
{
    /// <summary>
    /// 规划线程每完成一次 Tick 后触发。
    /// 适合做监控、观测和轻量状态同步，不建议在这里执行阻塞型 I/O。
    /// </summary>
    event Action<EnvironmentControlTickResult>? TickCompleted;

    /// <summary>
    /// 调度线程派发出到期命令时触发。
    /// 适合把命令快速转交给外部执行器、总线或适配层。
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
