namespace Awing.EnvironmentControl.Domain.Models;

public sealed record LiteDbCollectionSnapshot(
    string Name,
    int DocumentCount,
    IReadOnlyList<string> FieldPaths,
    IReadOnlyList<LiteDbDocumentSnapshot> Documents);
