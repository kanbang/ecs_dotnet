using Awing.EnvironmentControl.Domain.AIECCS.Abstractions;
using Awing.EnvironmentControl.Domain.AIECCS.Models;

namespace Awing.EnvironmentControl.Domain.AIECCS.Runtime;

public sealed class V1PhysicsStateCalculator : IPhysicsStateCalculator
{
    public PsychrometricState Calculate(
        EstimatedEnvironmentState state,
        IReadOnlyDictionary<string, ParameterEstimate> parameters)
    {
        if (state.IndoorTemperatureC is null || state.IndoorHumidityPercent is null)
        {
            return new PsychrometricState(null, null, null);
        }

        var temperature = state.IndoorTemperatureC.Value;
        var relativeHumidity = Math.Clamp(state.IndoorHumidityPercent.Value, 0, 100);

        var saturationVaporPressure = 6.112 * Math.Exp((17.67 * temperature) / (temperature + 243.5));
        var actualVaporPressure = saturationVaporPressure * (relativeHumidity / 100.0);
        var absoluteHumidity = 216.7 * (actualVaporPressure / (temperature + 273.15));
        var alpha = Math.Log(actualVaporPressure / 6.112);
        var dewPoint = (243.5 * alpha) / (17.67 - alpha);
        var humidityRatio = 0.62198 * (actualVaporPressure / (1013.25 - actualVaporPressure));
        var enthalpy = 1.006 * temperature + humidityRatio * (2501 + 1.86 * temperature);

        return new PsychrometricState(
            AbsoluteHumidityGramsPerCubicMeter: absoluteHumidity,
            DewPointC: dewPoint,
            EnthalpyKjPerKgDryAir: enthalpy);
    }
}

public sealed class V1PerceivedTemperatureCalculator : IPerceivedTemperatureCalculator
{
    public PerceivedTemperature Calculate(
        EstimatedEnvironmentState state,
        PsychrometricState psychrometricState,
        IReadOnlyDictionary<string, ParameterEstimate> parameters)
    {
        if (state.IndoorTemperatureC is null)
        {
            return new PerceivedTemperature(null, "v1", Array.Empty<string>());
        }

        var indoorTemperature = state.IndoorTemperatureC.Value;
        var humidity = state.IndoorHumidityPercent ?? 60;
        var airSpeed = state.AirSpeedMetersPerSecond ?? 0;

        var humidityPenalty = Math.Max(0, humidity - 60) * 0.03;
        var airflowCooling = airSpeed * 1.2;
        var perceivedTemperature = indoorTemperature + humidityPenalty - airflowCooling;

        return new PerceivedTemperature(
            ValueC: perceivedTemperature,
            ModelVersion: "v1",
            Contributors: ["IndoorTemperatureC", "IndoorHumidityPercent", "AirSpeedMetersPerSecond"]);
    }
}

public sealed class V1VentilationDemandGenerator : IVentilationDemandGenerator
{
    private const double MinimumBaseAirflowPerBird = 0.7;
    private const double MaximumBaseAirflowPerBird = 8.0;
    private const double TargetPerceivedTemperature = 22.0;

    public VentilationDemand Generate(
        AieccsCycleInput input,
        EstimatedEnvironmentState state,
        PsychrometricState psychrometricState,
        PerceivedTemperature perceivedTemperature,
        IReadOnlyDictionary<string, ParameterEstimate> parameters)
    {
        var flockSize = Math.Max(0, input.Flock.Quantity);
        var infiltrationRate = parameters.GetValueOrDefault("L_f")?.Value ?? 0.10;
        var dischargeCoefficient = parameters.GetValueOrDefault("C_d")?.Value ?? 0.62;
        var moistureProductionCoefficient = parameters.GetValueOrDefault("MoistureProductionCoefficient")?.Value ?? 1.0;
        var leakageCompensationFactor = 1.0 + infiltrationRate;
        var deliveryEfficiencyFactor = Math.Clamp(dischargeCoefficient / 0.62, 0.85, 1.15);
        var minimumAirflow = flockSize * MinimumBaseAirflowPerBird * leakageCompensationFactor;
        var maximumAirflow = flockSize * MaximumBaseAirflowPerBird * Math.Max(1.0, leakageCompensationFactor * 0.95);

        double? targetAirflow = null;
        var reasons = new List<string>();

        if (perceivedTemperature.ValueC is not null)
        {
            var thermalDelta = perceivedTemperature.ValueC.Value - TargetPerceivedTemperature;
            targetAirflow = minimumAirflow + (Math.Max(0, thermalDelta) * flockSize * 0.8 / deliveryEfficiencyFactor);
            reasons.Add($"Perceived temperature delta = {thermalDelta:0.###}C");
        }
        else
        {
            targetAirflow = minimumAirflow;
            reasons.Add("Perceived temperature unavailable, fallback to minimum airflow");
        }

        if (state.AmmoniaPpm is not null && state.AmmoniaPpm.Value > 15)
        {
            targetAirflow += flockSize * 0.5 / deliveryEfficiencyFactor;
            reasons.Add("Ammonia high, increased airflow target");
        }

        if (state.IndoorHumidityPercent is not null && state.IndoorHumidityPercent.Value > 75)
        {
            targetAirflow += flockSize * 0.3 * moistureProductionCoefficient / deliveryEfficiencyFactor;
            reasons.Add("Humidity high, increased airflow target");
        }

        targetAirflow = Math.Clamp(targetAirflow ?? minimumAirflow, minimumAirflow, maximumAirflow);
        reasons.Add($"Leakage compensation factor = {leakageCompensationFactor:0.###}");
        reasons.Add($"Delivery efficiency factor = {deliveryEfficiencyFactor:0.###}");
        reasons.Add($"Moisture production coefficient = {moistureProductionCoefficient:0.###}");

        var allowPulse = targetAirflow <= minimumAirflow * 1.2;
        var modes = allowPulse
            ? new[] { "MiniVentilation", "PulseVentilation" }
            : new[] { "MiniVentilation", "TransitionalVentilation", "LongitudinalVentilation" };

        return new VentilationDemand(
            TargetAirflowCubicMetersPerHour: targetAirflow,
            MinimumAirflowCubicMetersPerHour: minimumAirflow,
            MaximumAirflowCubicMetersPerHour: maximumAirflow,
            MaxRampRateCubicMetersPerHourPerMinute: flockSize * 0.8,
            AllowPulseMode: allowPulse,
            RecommendedPulseCycle: allowPulse ? TimeSpan.FromMinutes(5) : null,
            AllowedModes: modes,
            Reasons: reasons);
    }
}

public sealed class V1DemandCoordinator : IDemandCoordinator
{
    private readonly IVentilationDemandGenerator _ventilationDemandGenerator;
    private const double CoolingPerceivedTemperatureThresholdC = 26.0;

    public V1DemandCoordinator(IVentilationDemandGenerator ventilationDemandGenerator)
    {
        _ventilationDemandGenerator = ventilationDemandGenerator;
    }

    public CoordinatedDemand BuildDemand(
        AieccsCycleInput input,
        EstimatedEnvironmentState state,
        PsychrometricState psychrometricState,
        PerceivedTemperature perceivedTemperature,
        IReadOnlyDictionary<string, ParameterEstimate> parameters)
    {
        var ventilation = _ventilationDemandGenerator.Generate(
            input,
            state,
            psychrometricState,
            perceivedTemperature,
            parameters);
        var cooling = BuildCoolingDemand(input, state, perceivedTemperature, parameters);

        return new CoordinatedDemand(
            Ventilation: ventilation,
            Heating: new HeatingDemand(null, false, ["Heating V1 not enabled yet"]),
            Cooling: cooling,
            PriorityMode: "VentilationFirst",
            CoordinationReasons: ["Stage1 V1 demand coordinator"]);
    }

    private static CoolingDemand BuildCoolingDemand(
        AieccsCycleInput input,
        EstimatedEnvironmentState state,
        PerceivedTemperature perceivedTemperature,
        IReadOnlyDictionary<string, ParameterEstimate> parameters)
    {
        var reasons = new List<string>();
        var wetPadEfficiency = parameters.GetValueOrDefault("WetPadEfficiency")?.Value ?? 0.72;

        if (perceivedTemperature.ValueC is null)
        {
            return new CoolingDemand(null, false, ["Perceived temperature unavailable, cooling demand not enabled"]);
        }

        if (state.OutdoorTemperatureC is null || state.OutdoorHumidityPercent is null)
        {
            return new CoolingDemand(null, false, ["Outdoor state unavailable, cooling demand not enabled"]);
        }

        var thermalExcess = perceivedTemperature.ValueC.Value - CoolingPerceivedTemperatureThresholdC;
        if (thermalExcess <= 0)
        {
            return new CoolingDemand(null, false, ["Perceived temperature below cooling threshold"]);
        }

        var humiditySuppression = Math.Clamp((state.OutdoorHumidityPercent.Value - 70.0) / 25.0, 0.0, 0.9);
        var outdoorAssist = Math.Clamp(state.OutdoorTemperatureC.Value - 24.0, 0.0, 12.0);
        var effectiveEfficiency = Math.Clamp(wetPadEfficiency * (1.0 - humiditySuppression), 0.15, 0.90);
        var targetCoolingPowerKw = thermalExcess * Math.Max(0, input.Flock.Quantity) * 0.004 * (1.0 + outdoorAssist * 0.08) * effectiveEfficiency;

        reasons.Add($"Perceived temperature excess = {thermalExcess:0.###}C");
        reasons.Add($"Wet pad efficiency = {wetPadEfficiency:0.###}");
        reasons.Add($"Outdoor humidity suppression = {humiditySuppression:0.###}");

        return new CoolingDemand(
            TargetCoolingPowerKw: Math.Max(0.0, targetCoolingPowerKw),
            Enabled: targetCoolingPowerKw > 0.01,
            Reasons: reasons);
    }
}

public sealed class V1ControlSolver : IControlSolver
{
    private const double DefaultFanCapacity = 1000.0;

    public IReadOnlyList<ControlCandidate> Solve(
        CoordinatedDemand demand,
        EstimatedEnvironmentState state,
        EquipmentStatusSnapshot equipment)
    {
        var targetAirflow = demand.Ventilation.TargetAirflowCubicMetersPerHour ?? 0;
        var runningFansNeeded = equipment.Fans.Count == 0
            ? 0
            : (int)Math.Ceiling(targetAirflow / DefaultFanCapacity);
        runningFansNeeded = Math.Clamp(runningFansNeeded, 0, equipment.Fans.Count);

        var orderedFans = equipment.Fans.OrderBy(f => f.FanId).ToList();
        var fanCommands = orderedFans
            .Select((fan, index) =>
            {
                var shouldRun = index < runningFansNeeded;
                return new FanCommand(
                    fan.FanId,
                    shouldRun,
                    shouldRun ? Math.Min(100, Math.Max(30, (targetAirflow / Math.Max(1, runningFansNeeded)) / 10.0)) : 0);
            })
            .ToArray();

        var inletOpening = runningFansNeeded == 0
            ? 10.0
            : Math.Min(100, 15 + runningFansNeeded * 10.0);
        var inletCommands = equipment.Inlets
            .Select(inlet => new InletCommand(inlet.InletId, inletOpening))
            .ToArray();
        var coolingIntensity = demand.Cooling.TargetCoolingPowerKw is null
            ? 0
            : Math.Clamp(demand.Cooling.TargetCoolingPowerKw.Value * 12.0, 20.0, 100.0);
        var coolingCommands = BuildCoolingCommands(demand, coolingIntensity);

        var mode = demand.Ventilation.AllowPulseMode
            ? "PulseVentilation"
            : runningFansNeeded <= 1 ? "MiniVentilation" : "TransitionalVentilation";
        if (demand.Cooling.Enabled)
        {
            mode = $"{mode}+Cooling";
        }

        return
        [
            new ControlCandidate(
                CandidateId: "v1-primary",
                Mode: mode,
                FanCommands: fanCommands,
                InletCommands: inletCommands,
                CoolingCommands: coolingCommands,
                Score: targetAirflow,
                ScoreReasons: ["Single candidate V1 solver"])
        ];
    }

    private static CoolingCommand[] BuildCoolingCommands(CoordinatedDemand demand, double coolingIntensity)
    {
        var wetPadEnabled = demand.Cooling.Enabled;
        return
        [
            new CoolingCommand("CoolingLoop", demand.Cooling.Enabled, demand.Cooling.Enabled ? coolingIntensity : 0),
            new CoolingCommand("WetPad", wetPadEnabled, wetPadEnabled ? coolingIntensity : 0)
        ];
    }
}
