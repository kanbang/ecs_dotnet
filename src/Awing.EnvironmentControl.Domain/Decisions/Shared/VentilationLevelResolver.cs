using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Decisions.Shared;
/// <summary>
/// 通风档位解析器。
/// 负责在过渡/纵向档位集合中，根据需求风量、温度或强制档位名选出最合适的执行档位。
/// </summary>
internal static class VentilationLevelResolver
{
    /// <summary>
    /// 依据目标风量解析过渡通风档位。
    /// 优先命中显式区间，其次在相邻区间缝隙中按距离选最近档位。
    /// </summary>
    public static TransitionalVentilationLevelConfiguration? ResolveTransitionalLevel(
        IReadOnlyList<TransitionalVentilationLevelConfiguration> levels,
        double targetAirVolume,
        string? forcedLevelName = null)
    {
        if (!string.IsNullOrWhiteSpace(forcedLevelName))
        {
            var forced = levels.FirstOrDefault(level => string.Equals(level.LevelName, forcedLevelName, StringComparison.Ordinal));
            if (forced is not null)
            {
                return forced;
            }
        }

        var ordered = levels.OrderBy(level => level.Sort).ToList();
        var candidates = ordered
            .Where(level => level.AirVolume.Count > 0)
            .Select(level => new TransitionalLevelRange(level, level.AirVolume.Min(), level.AirVolume.Max()))
            .ToList();

        if (candidates.Count == 0)
        {
            return ordered.FirstOrDefault();
        }

        if (targetAirVolume <= candidates[0].Min)
        {
            return candidates[0].Level;
        }

        if (targetAirVolume >= candidates[^1].Max)
        {
            return candidates[^1].Level;
        }

        var matching = candidates.FirstOrDefault(level => targetAirVolume >= level.Min && targetAirVolume <= level.Max);
        if (matching is not null)
        {
            return matching.Level;
        }

        for (var i = 0; i < candidates.Count - 1; i++)
        {
            var lower = candidates[i];
            var upper = candidates[i + 1];
            if (targetAirVolume <= lower.Max || targetAirVolume >= upper.Min)
            {
                continue;
            }

            var lowerDistance = targetAirVolume - lower.Max;
            var upperDistance = upper.Min - targetAirVolume;
            return lowerDistance <= upperDistance ? lower.Level : upper.Level;
        }

        return candidates
            .OrderBy(level => Math.Min(Math.Abs(targetAirVolume - level.Min), Math.Abs(targetAirVolume - level.Max)))
            .ThenBy(level => level.Level.Sort)
            .Select(level => level.Level)
            .FirstOrDefault();
    }

    /// <summary>
    /// 依据舍内温度解析纵向档位。
    /// 先按温差门槛筛选，再在允许范围内选择最高可达档位。
    /// </summary>
    public static LongitudinalVentilationLevelConfiguration? ResolveLongitudinalLevelByTemperature(
        EnvironmentControlConfiguration configuration,
        ResolvedVentilationContext context,
        double? indoorAverageTemperature)
    {
        if (indoorAverageTemperature is null || context.StartLongWindTemperature is null)
        {
            return null;
        }

        var maxAllowedLevelIndex = context.LongitudinalLevelLimitTemperature;
        var eligible = configuration.Ventilation.LongitudinalLevels
            .Where(level => maxAllowedLevelIndex is null || ExtractLevelIndex(level.LevelName) <= maxAllowedLevelIndex)
            .Where(level => indoorAverageTemperature.Value >= context.StartLongWindTemperature.Value + level.StartTempDeviation)
            .OrderBy(level => ExtractLevelIndex(level.LevelName))
            .ToList();

        return eligible.LastOrDefault()
            ?? configuration.Ventilation.LongitudinalLevels
                .Where(level => maxAllowedLevelIndex is null || ExtractLevelIndex(level.LevelName) <= maxAllowedLevelIndex)
                .OrderBy(level => Math.Abs((context.StartLongWindTemperature.Value + level.StartTempDeviation) - indoorAverageTemperature.Value))
                .ThenBy(level => ExtractLevelIndex(level.LevelName))
                .FirstOrDefault();
    }

    /// <summary>
    /// 依据目标风量解析纵向档位。
    /// 主要用于执行目标映射阶段：当最终需求风量已经确定后，从允许的纵向档位中选出风量最接近的一档。
    /// 若指定了 forcedLevelName，则优先直接返回该档位。
    /// </summary>
    public static LongitudinalVentilationLevelConfiguration? ResolveLongitudinalLevelByDemand(
        EnvironmentControlConfiguration configuration,
        ResolvedVentilationContext context,
        double demandAirVolume,
        string? forcedLevelName = null)
    {
        if (!string.IsNullOrWhiteSpace(forcedLevelName))
        {
            return configuration.Ventilation.LongitudinalLevels
                .FirstOrDefault(level => string.Equals(level.LevelName, forcedLevelName, StringComparison.Ordinal));
        }

        var maxAllowedLevelIndex = context.LongitudinalLevelLimitTemperature;
        return configuration.Ventilation.LongitudinalLevels
            .Where(level => maxAllowedLevelIndex is null || ExtractLevelIndex(level.LevelName) <= maxAllowedLevelIndex)
            .OrderBy(level => Math.Abs(level.LevelAirVolume - demandAirVolume))
            .ThenBy(level => ExtractLevelIndex(level.LevelName))
            .FirstOrDefault();
    }

    /// <summary>
    /// 在过渡通风档位序列中，求出“从当前档位向目标档位逼近一步”后的下一档。
    /// 用于同模式内的渐进升档/降档，避免一拍直接跨越多个档位。
    /// </summary>
    public static string? ResolveAdjacentTransitionalLevel(
        EnvironmentControlConfiguration configuration,
        string? currentLevel,
        string? desiredLevel)
    {
        var ordered = configuration.Ventilation.TransitionalLevels
            .OrderBy(item => item.Sort)
            .Select(item => item.LevelName)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Cast<string>()
            .ToList();
        return ResolveAdjacentLevel(ordered, currentLevel, desiredLevel);
    }

    /// <summary>
    /// 在纵向通风档位序列中，求出“从当前档位向目标档位逼近一步”后的下一档。
    /// 规则与过渡档位一致，只是排序依据改为档位名称中的数字序号。
    /// </summary>
    public static string? ResolveAdjacentLongitudinalLevel(
        EnvironmentControlConfiguration configuration,
        string? currentLevel,
        string? desiredLevel)
    {
        var ordered = configuration.Ventilation.LongitudinalLevels
            .OrderBy(item => ExtractLevelIndex(item.LevelName))
            .Select(item => item.LevelName)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Cast<string>()
            .ToList();
        return ResolveAdjacentLevel(ordered, currentLevel, desiredLevel);
    }

    /// <summary>
    /// 获取过渡通风中的第一档名称。
    /// 常用于初始化状态或作为缺省回退档位。
    /// </summary>
    public static string? GetFirstTransitionalLevel(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.TransitionalLevels.OrderBy(item => item.Sort).FirstOrDefault()?.LevelName;

    /// <summary>
    /// 获取过渡通风中的最后一档名称。
    /// 常用于需要明确最高过渡档位时的快捷访问。
    /// </summary>
    public static string? GetLastTransitionalLevel(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.TransitionalLevels.OrderBy(item => item.Sort).LastOrDefault()?.LevelName;

    /// <summary>
    /// 获取纵向通风中的第一档名称。
    /// 这里按档位名称中提取出的数字序号排序。
    /// </summary>
    public static string? GetFirstLongitudinalLevel(EnvironmentControlConfiguration configuration) =>
        configuration.Ventilation.LongitudinalLevels.OrderBy(item => ExtractLevelIndex(item.LevelName)).FirstOrDefault()?.LevelName;

    /// <summary>
    /// 比较两个档位名称的高低关系。
    /// 结果为 -1/0/1，可直接用于判断升档、降档或保持。
    /// </summary>
    public static int CompareLevel(string? targetLevel, string? currentLevel) =>
        Math.Sign(ExtractLevelIndex(targetLevel) - ExtractLevelIndex(currentLevel));

    /// <summary>
    /// 从档位名称中提取数字序号。
    /// 例如“档位4”会解析为 4；若为空或不含数字，则返回 0。
    /// </summary>
    public static int ExtractLevelIndex(string? levelName)
    {
        if (string.IsNullOrWhiteSpace(levelName))
        {
            return 0;
        }

        var digits = new string(levelName.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var value) ? value : 0;
    }

    /// <summary>
    /// 在一个有序档位序列中，从当前档位向目标档位只推进一档。
    /// 这是渐进收敛的核心逻辑：如果已到目标档位则原样返回，否则只前进或后退一步。
    /// </summary>
    private static string? ResolveAdjacentLevel(IReadOnlyList<string> orderedLevels, string? currentLevel, string? desiredLevel)
    {
        if (orderedLevels.Count == 0 || string.IsNullOrWhiteSpace(desiredLevel))
        {
            return desiredLevel;
        }

        var desiredIndex = FindLevelIndex(orderedLevels, desiredLevel);
        if (desiredIndex < 0)
        {
            return desiredLevel;
        }

        if (string.IsNullOrWhiteSpace(currentLevel))
        {
            return orderedLevels[Math.Min(desiredIndex, orderedLevels.Count - 1)];
        }

        var currentIndex = FindLevelIndex(orderedLevels, currentLevel);
        if (currentIndex < 0)
        {
            return orderedLevels[Math.Min(desiredIndex, orderedLevels.Count - 1)];
        }

        if (currentIndex == desiredIndex)
        {
            return orderedLevels[currentIndex];
        }

        return desiredIndex > currentIndex
            ? orderedLevels[Math.Min(currentIndex + 1, orderedLevels.Count - 1)]
            : orderedLevels[Math.Max(currentIndex - 1, 0)];
    }

    /// <summary>
    /// 在有序档位列表中查找给定档位名的下标。
    /// 找不到时返回 -1。
    /// </summary>
    private static int FindLevelIndex(IReadOnlyList<string> orderedLevels, string? levelName)
    {
        for (var index = 0; index < orderedLevels.Count; index++)
        {
            if (string.Equals(orderedLevels[index], levelName, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// 过渡档位的风量区间投影对象。
    /// 把一个过渡档位压平成最小/最大风量区间，便于做区间命中和相邻缝隙比较。
    /// </summary>
    private sealed record TransitionalLevelRange(
        TransitionalVentilationLevelConfiguration Level,
        int Min,
        int Max);
}
