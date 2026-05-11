using System.Collections.Generic;

namespace Awing.EnvironmentControl.App.ViewModels;

public sealed record AieccsVisualizationStageViewModel(
    string Title,
    string Subtitle,
    string AccentBrush,
    string Status,
    string Summary,
    IReadOnlyList<SimulationKeyValueRowViewModel> Metrics,
    IReadOnlyList<string> Notes);

public sealed record AieccsVisualizationCandidateViewModel(
    string CandidateId,
    string Mode,
    string Score,
    string Summary,
    string AccentBrush,
    bool IsSelected,
    IReadOnlyList<string> Reasons);

public sealed record AieccsVisualizationComparisonRowViewModel(
    string Metric,
    string CurrentValue,
    string HistoricalValue,
    string Delta,
    string DeltaBrush);

public sealed record AieccsSpatialNodeViewModel(
    string Title,
    string Value,
    string Detail,
    double Left,
    double Top,
    double Width,
    double Height,
    string Background,
    string Border);

public sealed record AieccsSpatialLinkViewModel(
    double Left,
    double Top,
    double Width,
    double Height,
    double LabelLeft,
    double LabelTop,
    double LabelWidth,
    string Background,
    string Border,
    string Label);
