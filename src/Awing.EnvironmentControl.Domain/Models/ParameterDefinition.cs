namespace Awing.EnvironmentControl.Domain.Models;

public sealed record ParameterDefinition(
    string ChineseName,
    string EnglishName,
    string DataType,
    string Description,
    ParameterSource Source,
    IReadOnlyList<ParameterBinding> Bindings);

public enum ParameterSource
{
    Configuration,
    RuntimeInput
}
