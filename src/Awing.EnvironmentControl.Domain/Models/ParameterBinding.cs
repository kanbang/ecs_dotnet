namespace Awing.EnvironmentControl.Domain.Models;

public sealed record ParameterBinding(
    string CollectionName,
    string FieldPath,
    string Notes);
