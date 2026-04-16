namespace Awing.EnvironmentControl.Domain.Models;

public sealed record ProcessSectionDefinition(
    string Title,
    string NormalizedTitle,
    IReadOnlyList<ParameterDefinition> ConfigurationParameters,
    IReadOnlyList<ParameterDefinition> InputParameters);
