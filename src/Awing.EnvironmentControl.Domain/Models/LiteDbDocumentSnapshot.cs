namespace Awing.EnvironmentControl.Domain.Models;

public sealed record LiteDbDocumentSnapshot(
    int Index,
    string Json,
    IReadOnlyList<PropertyValueSnapshot> Properties);
