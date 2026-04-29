using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Execution;

/// <summary>
/// 把“已发布周期”转换成可被高频执行时钟消费的命令时间线。
/// 设计目标是把低频规划与高频执行解耦：
/// 规划只负责更新已发布命令集合，执行循环只负责按时间推进并派发到点命令。
/// </summary>
public interface IControlCommandScheduler
{
    /// <summary>
    /// 根据当前已发布周期建立命令调度状态。
    /// 初始化时会跳过时钟起点之前的历史命令，避免旧命令被重放。
    /// </summary>
    ControlCommandScheduleState Initialize(
        IReadOnlyList<VentilationCyclePlan> publishedCycles,
        DateTimeOffset clockStartTime,
        CommandCatchUpMode catchUpMode);

    /// <summary>
    /// 用新一轮已发布周期更新调度状态。
    /// 仅替换 updatedAt 之后的未来命令，已过去或已到时的命令保持不变。
    /// </summary>
    ControlCommandScheduleUpdate UpdatePlan(
        ControlCommandScheduleState state,
        IReadOnlyList<VentilationCyclePlan> publishedCycles,
        DateTimeOffset updatedAt,
        CommandCatchUpMode catchUpMode);

    /// <summary>
    /// 把执行时钟推进到指定时间，并返回截至该时刻所有应派发但尚未派发的命令。
    /// </summary>
    ControlCommandDispatchResult AdvanceTo(
        ControlCommandScheduleState state,
        DateTimeOffset now);
}
