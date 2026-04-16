namespace Awing.EnvironmentControl.Domain.Models;

public sealed record PropertyValueSnapshot(
    string Path,
    string ValueType,
    string Value);
