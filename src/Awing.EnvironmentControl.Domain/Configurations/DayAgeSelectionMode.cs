namespace Awing.EnvironmentControl.Domain.Configurations;
/// <summary>
/// 按目标日龄选择曲线点的策略。
/// 既用于业务曲线解析，也用于呼吸量点、分析服务等需要“按日龄/数值命中配置”的场景。
/// </summary>
public enum DayAgeSelectionMode
{
    /// <summary>
    /// 选择距离目标值最近的记录。
    /// 适合把曲线视作离散档位，而不是连续趋势时使用。
    /// </summary>
    Nearest = 0,
    /// <summary>
    /// 选择“小于等于目标值”的最大记录。
    /// 更贴近很多业务配置“到某日龄后生效”的台阶式语义。
    /// </summary>
    MaxBelowOrEqual = 1,
    /// <summary>
    /// 选择“大于等于目标值”的最小记录。
    /// 常用于偏保守地提前采用上一级配置值。
    /// </summary>
    MinAboveOrEqual = 2,
    /// <summary>
    /// 在上下界记录之间做线性插值。
    /// 更适合把配置解释成连续曲线，而不是纯台阶。
    /// </summary>
    LinearInterpolation = 3
}
