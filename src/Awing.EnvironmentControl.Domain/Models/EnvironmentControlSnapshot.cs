namespace Awing.EnvironmentControl.Domain.Models;

public sealed record EnvironmentControlSnapshot(
    string SourceDocumentPath,
    string DatabasePath,
    IReadOnlyList<ProcessSectionDefinition> Sections,
    IReadOnlyList<LiteDbCollectionSnapshot> Collections);
