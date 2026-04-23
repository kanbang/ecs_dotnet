using Awing.EnvironmentControl.Domain.Analysis;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.App.Services;

public sealed class ConfigurationComputationAppService
{
    private readonly EnvironmentControlComputationService _computationService = new();

    public DayAgeVentilationCurveEntry? ResolveVentilationCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        _computationService.ResolveVentilationCurve(configuration, dayAge, mode);

    public DayAgeRespiratoryCurveEntry? ResolveRespiratoryCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        _computationService.ResolveRespiratoryCurve(configuration, dayAge, mode);

    public OutdoorRespiratoryPoint? ResolveRespiratoryPoint(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        double outdoorTemperature,
        DayAgeSelectionMode mode) =>
        _computationService.ResolveRespiratoryPoint(configuration, dayAge, outdoorTemperature, mode);

    public DayAgeTemperatureCurveEntry? ResolveTemperatureCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        _computationService.ResolveTemperatureCurve(configuration, dayAge, mode);

    public DayAgeWeatherCurveEntry? ResolveWeatherCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        _computationService.ResolveWeatherCurve(configuration, dayAge, mode);

    public DayAgeWeightCurveEntry? ResolveWeightCurve(
        EnvironmentControlConfiguration configuration,
        int dayAge,
        DayAgeSelectionMode mode) =>
        _computationService.ResolveWeightCurve(configuration, dayAge, mode);

#pragma warning disable CS0618
    public EnvironmentControlComputationResult Compute(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlScenario scenario) =>
        _computationService.Compute(configuration, scenario);
#pragma warning restore CS0618

    public EnvironmentControlComputationResult Compute(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput input) =>
        _computationService.Compute(configuration, input);
}
