using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Validation.Models;

public sealed class ControllerComparisonOptions
{
    public double NumericTolerance { get; init; } = 0.01;
    public int PlannedCyclePreviewCount { get; init; } = 3;
    public int EventPreviewCount { get; init; } = 8;
    public bool IncludeReasonsInLogs { get; init; } = true;
}

public sealed class ControllerDifference
{
    public required int Step { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    public required string Category { get; init; }
    public required string Field { get; init; }
    public string? LegacyValue { get; init; }
    public string? StateMachineValue { get; init; }
    public string? Details { get; init; }
}

public sealed class ControllerTickComparison
{
    public required int Step { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    public required EnvironmentControlInputFrame InputFrame { get; init; }
    public required EnvironmentControlTickResult LegacyTick { get; init; }
    public required EnvironmentControlTickResult StateMachineTick { get; init; }
    public required IReadOnlyList<ControllerDifference> Differences { get; init; }
    public required string ReviewLog { get; init; }
    public bool HasDifferences => Differences.Count > 0;
}

public sealed class ParallelControllerComparisonResult
{
    public required IReadOnlyList<string> Logs { get; init; }
    public required IReadOnlyList<ControllerTickComparison> TickComparisons { get; init; }
    public required IReadOnlyList<ControllerDifference> Differences { get; init; }
    public required bool Passed { get; init; }
}
