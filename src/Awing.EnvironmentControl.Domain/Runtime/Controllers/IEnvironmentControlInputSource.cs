using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 高层运行宿主使用的输入源接口。
/// 调用方只需要提供“此刻如何采集一帧输入”，而不必自行编排 Tick 与调度循环。
/// </summary>
public interface IEnvironmentControlInputSource
{
    /// <summary>
    /// 为指定时刻创建一帧控制输入。
    /// </summary>
    EnvironmentControlInputFrame CreateInputFrame(DateTimeOffset now);
}
