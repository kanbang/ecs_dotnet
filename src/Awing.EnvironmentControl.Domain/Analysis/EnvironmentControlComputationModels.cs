using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Analysis;

/// <summary>
/// 解析后的通风画像。
/// 这是分析服务输出给 UI 的摘要对象，不直接参与运行时闭环控制。
/// </summary>
public sealed class ResolvedVentilationProfile
{
    public int CurrentDayAge { get; init; }
    public int CurrentQuantity { get; init; }
    public DayAgeTemperatureCurveEntry? ActiveTemperatureCurve { get; init; }
    public DayAgeWeatherCurveEntry? ActiveWeatherCurve { get; init; }
    public DayAgeVentilationCurveEntry? ActiveVentilationCurve { get; init; }
    public DayAgeRespiratoryCurveEntry? ActiveRespiratoryCurve { get; init; }
    public DayAgeWeightCurveEntry? ActiveWeightCurve { get; init; }
    public double? ResolvedComfortTemperature { get; init; }
    public double? ResolvedStartLongWindTemperature { get; init; }
    public int? ResolvedTranVentMinValue { get; init; }
    public int? ResolvedTranVentMaxValue { get; init; }
    public double? ResolvedMinVentilationBase { get; init; }
    public int? ResolvedCO2UpperLimit { get; init; }
    public int? ResolvedCO2LowerLimit { get; init; }
    public int? ResolvedNH3UpperLimit { get; init; }
    public double? ResolvedTargetHumidity { get; init; }
}

/// <summary>
/// 一次离线/工作台计算的完整结果。
/// 包括输入场景、解析画像以及按类别展开的值表。
/// </summary>
public sealed class EnvironmentControlComputationResult
{
    public required ResolvedVentilationProfile VentilationProfile { get; init; }
    public required EnvironmentControlInput Input { get; init; }
    public required IReadOnlyList<ResolvedValueDescriptor> Values { get; init; }
}

/// <summary>
/// 单个解析值描述项。
/// 供 UI 按“名称/值/公式/来源/函数/说明”维度展示。
/// </summary>
public sealed class ResolvedValueDescriptor
{
    public required string Key { get; init; }
    public required string Category { get; init; }
    public required string Name { get; init; }
    public required string Value { get; init; }
    public IReadOnlyList<ResolvedValueItemDescriptor> ValueItems { get; init; } = Array.Empty<ResolvedValueItemDescriptor>();
    public string? Unit { get; init; }
    public required string Formula { get; init; }
    public required string Source { get; init; }
    public required string FunctionName { get; init; }
    public string? Notes { get; init; }
}

/// <summary>
/// 复杂值的子项描述。
/// 当某个值本身是对象或集合时，UI 可按键值对展开显示。
/// </summary>
public sealed class ResolvedValueItemDescriptor
{
    public required string Name { get; init; }
    public required string Value { get; init; }
}
