using Awing.EnvironmentControl.Domain.AIECCS.Models;

namespace Awing.EnvironmentControl.Domain.AIECCS.Runtime;

public sealed class V1DynamicParameterEstimator : PlaceholderDynamicParameterEstimator
{
    private readonly InfiltrationRateEstimator _infiltrationRateEstimator;
    private readonly InletDischargeCoefficientEstimator _inletDischargeCoefficientEstimator;
    private readonly MoistureProductionCoefficientEstimator _moistureProductionCoefficientEstimator;
    private readonly WetPadEfficiencyEstimator _wetPadEfficiencyEstimator;

    public V1DynamicParameterEstimator(
        InfiltrationRateEstimator? infiltrationRateEstimator = null,
        InletDischargeCoefficientEstimator? inletDischargeCoefficientEstimator = null,
        MoistureProductionCoefficientEstimator? moistureProductionCoefficientEstimator = null,
        WetPadEfficiencyEstimator? wetPadEfficiencyEstimator = null)
    {
        _infiltrationRateEstimator = infiltrationRateEstimator ?? new InfiltrationRateEstimator();
        _inletDischargeCoefficientEstimator = inletDischargeCoefficientEstimator ?? new InletDischargeCoefficientEstimator();
        _moistureProductionCoefficientEstimator = moistureProductionCoefficientEstimator ?? new MoistureProductionCoefficientEstimator();
        _wetPadEfficiencyEstimator = wetPadEfficiencyEstimator ?? new WetPadEfficiencyEstimator();
    }

    public override IReadOnlyDictionary<string, ParameterEstimate> Estimate(
        AieccsCycleInput input,
        EstimatedEnvironmentState state,
        AieccsCycleState? previousState)
    {
        var estimates = new Dictionary<string, ParameterEstimate>(
            previousState?.DynamicParameterEstimates ?? new Dictionary<string, ParameterEstimate>());

        if (state.StaticPressurePa is double staticPressurePa)
        {
            estimates["L_f"] = _infiltrationRateEstimator.Estimate(
                staticPressurePa,
                input.Equipment.Inlets,
                previousState?.DynamicParameterEstimates.GetValueOrDefault("L_f"),
                input.Timestamp);

            estimates["C_d"] = _inletDischargeCoefficientEstimator.Estimate(
                staticPressurePa,
                input.Equipment.Inlets,
                previousState?.DynamicParameterEstimates.GetValueOrDefault("C_d"),
                input.Timestamp);
        }

        if (state.IndoorHumidityPercent is double indoorHumidityPercent)
        {
            estimates["MoistureProductionCoefficient"] = _moistureProductionCoefficientEstimator.Estimate(
                indoorHumidityPercent,
                input.Flock,
                previousState?.DynamicParameterEstimates.GetValueOrDefault("MoistureProductionCoefficient"),
                input.Timestamp);
        }

        if (state.IndoorTemperatureC is double indoorTemperatureC
            && state.OutdoorTemperatureC is double outdoorTemperatureC
            && state.OutdoorHumidityPercent is double outdoorHumidityPercent)
        {
            estimates["WetPadEfficiency"] = _wetPadEfficiencyEstimator.Estimate(
                indoorTemperatureC,
                outdoorTemperatureC,
                outdoorHumidityPercent,
                input.Equipment.WetPadEnabled,
                previousState?.DynamicParameterEstimates.GetValueOrDefault("WetPadEfficiency"),
                input.Timestamp);
        }

        return estimates;
    }
}

public sealed class InfiltrationRateEstimator
{
    private readonly double _learningRate;

    public InfiltrationRateEstimator(double learningRate = 0.1)
    {
        _learningRate = learningRate;
    }

    public ParameterEstimate Estimate(
        double staticPressurePa,
        IReadOnlyList<InletStatusSnapshot> inlets,
        ParameterEstimate? previousEstimate,
        DateTimeOffset estimatedAt)
    {
        var averageInletOpening = inlets.Count == 0
            ? 0
            : inlets.Average(inlet => inlet.OpeningPercent ?? 0) / 100.0;

        var rawLeakiness = staticPressurePa <= 0
            ? 0.15
            : Math.Clamp((1.0 - averageInletOpening) * 0.2 + 5.0 / staticPressurePa, 0.02, 0.35);
        var smoothed = Smooth(previousEstimate?.Value, rawLeakiness);

        return new ParameterEstimate(
            ParameterName: "L_f",
            Value: smoothed,
            Confidence: 0.4,
            EstimatedAt: estimatedAt,
            Source: "V1DynamicParameterEstimator");
    }

    private double Smooth(double? previous, double current) =>
        previous is null
            ? current
            : previous.Value + _learningRate * (current - previous.Value);
}

public sealed class InletDischargeCoefficientEstimator
{
    private readonly double _learningRate;

    public InletDischargeCoefficientEstimator(double learningRate = 0.08)
    {
        _learningRate = learningRate;
    }

    public ParameterEstimate Estimate(
        double staticPressurePa,
        IReadOnlyList<InletStatusSnapshot> inlets,
        ParameterEstimate? previousEstimate,
        DateTimeOffset estimatedAt)
    {
        var averageOpening = inlets.Count == 0
            ? 0.3
            : Math.Max(0.1, inlets.Average(inlet => inlet.OpeningPercent ?? 30) / 100.0);

        var rawCd = Math.Clamp(0.5 + averageOpening * 0.25 - Math.Min(staticPressurePa, 60) * 0.001, 0.5, 0.85);
        var smoothed = Smooth(previousEstimate?.Value, rawCd);

        return new ParameterEstimate(
            ParameterName: "C_d",
            Value: smoothed,
            Confidence: 0.35,
            EstimatedAt: estimatedAt,
            Source: "V1DynamicParameterEstimator");
    }

    private double Smooth(double? previous, double current) =>
        previous is null
            ? current
            : previous.Value + _learningRate * (current - previous.Value);
}

public sealed class MoistureProductionCoefficientEstimator
{
    private readonly double _learningRate;

    public MoistureProductionCoefficientEstimator(double learningRate = 0.08)
    {
        _learningRate = learningRate;
    }

    public ParameterEstimate Estimate(
        double indoorHumidityPercent,
        FlockSnapshot flock,
        ParameterEstimate? previousEstimate,
        DateTimeOffset estimatedAt)
    {
        var humidityFactor = Math.Clamp((indoorHumidityPercent - 55.0) / 30.0, 0.7, 1.6);
        var weightFactor = flock.AverageWeightKg is null
            ? 1.0
            : Math.Clamp(0.8 + flock.AverageWeightKg.Value, 0.8, 2.5);
        var rawCoefficient = Math.Clamp(humidityFactor * weightFactor, 0.6, 2.5);
        var smoothed = Smooth(previousEstimate?.Value, rawCoefficient);

        return new ParameterEstimate(
            ParameterName: "MoistureProductionCoefficient",
            Value: smoothed,
            Confidence: 0.3,
            EstimatedAt: estimatedAt,
            Source: "V1DynamicParameterEstimator");
    }

    private double Smooth(double? previous, double current) =>
        previous is null
            ? current
            : previous.Value + _learningRate * (current - previous.Value);
}

public sealed class WetPadEfficiencyEstimator
{
    private readonly double _learningRate;

    public WetPadEfficiencyEstimator(double learningRate = 0.06)
    {
        _learningRate = learningRate;
    }

    public ParameterEstimate Estimate(
        double indoorTemperatureC,
        double outdoorTemperatureC,
        double outdoorHumidityPercent,
        bool wetPadEnabled,
        ParameterEstimate? previousEstimate,
        DateTimeOffset estimatedAt)
    {
        var dryBulbDelta = Math.Max(0.0, outdoorTemperatureC - indoorTemperatureC);
        var humidityPenalty = Math.Clamp((outdoorHumidityPercent - 55.0) / 45.0, 0.0, 0.8);
        var activationBias = wetPadEnabled ? 0.05 : -0.03;
        var rawEfficiency = Math.Clamp(0.72 + dryBulbDelta * 0.01 - humidityPenalty + activationBias, 0.45, 0.90);
        var smoothed = Smooth(previousEstimate?.Value, rawEfficiency);

        return new ParameterEstimate(
            ParameterName: "WetPadEfficiency",
            Value: smoothed,
            Confidence: wetPadEnabled ? 0.45 : 0.25,
            EstimatedAt: estimatedAt,
            Source: "V1DynamicParameterEstimator");
    }

    private double Smooth(double? previous, double current) =>
        previous is null
            ? current
            : previous.Value + _learningRate * (current - previous.Value);
}
