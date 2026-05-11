using Awing.EnvironmentControl.Domain.AIECCS.Abstractions;
using Awing.EnvironmentControl.Domain.AIECCS.Models;

namespace Awing.EnvironmentControl.Domain.AIECCS.Runtime;

/// <summary>
/// 阶段一默认实现，只提供稳定骨架与最小可运行占位逻辑。
/// 后续阶段会逐步替换为真实的物理、需求、求解与安全实现。
/// </summary>
public sealed class PassThroughEnvironmentStateEstimator : IEnvironmentStateEstimator
{
    public EstimatedEnvironmentState Estimate(AieccsCycleInput input) =>
        new(
            input.Timestamp,
            input.Sensors.IndoorTemperatureC,
            input.Sensors.IndoorHumidityPercent,
            input.Sensors.OutdoorTemperatureC,
            input.Sensors.OutdoorHumidityPercent,
            input.Sensors.StaticPressurePa,
            input.Sensors.AirSpeedMetersPerSecond,
            input.Sensors.AmmoniaPpm,
            input.Sensors.CarbonDioxidePpm,
            new StateQualityReport(false, Array.Empty<string>()));
}

public sealed class PlaceholderPhysicsStateCalculator : IPhysicsStateCalculator
{
    public PsychrometricState Calculate(EstimatedEnvironmentState state, IReadOnlyDictionary<string, ParameterEstimate> parameters) =>
        new(
            AbsoluteHumidityGramsPerCubicMeter: null,
            DewPointC: null,
            EnthalpyKjPerKgDryAir: null);
}

public sealed class PlaceholderPerceivedTemperatureCalculator : IPerceivedTemperatureCalculator
{
    public PerceivedTemperature Calculate(
        EstimatedEnvironmentState state,
        PsychrometricState psychrometricState,
        IReadOnlyDictionary<string, ParameterEstimate> parameters) =>
        new(
            ValueC: state.IndoorTemperatureC,
            ModelVersion: "stage1-placeholder",
            Contributors: ["IndoorTemperatureC"]);
}

public class PlaceholderDynamicParameterEstimator : IDynamicParameterEstimator
{
    public virtual IReadOnlyDictionary<string, ParameterEstimate> Estimate(
        AieccsCycleInput input,
        EstimatedEnvironmentState state,
        AieccsCycleState? previousState)
    {
        var inherited = previousState?.DynamicParameterEstimates
            ?? new Dictionary<string, ParameterEstimate>();

        return new Dictionary<string, ParameterEstimate>(inherited);
    }
}

public sealed class PlaceholderDemandCoordinator : IDemandCoordinator
{
    public CoordinatedDemand BuildDemand(
        AieccsCycleInput input,
        EstimatedEnvironmentState state,
        PsychrometricState psychrometricState,
        PerceivedTemperature perceivedTemperature,
        IReadOnlyDictionary<string, ParameterEstimate> parameters)
    {
        var ventilation = new VentilationDemand(
            TargetAirflowCubicMetersPerHour: null,
            MinimumAirflowCubicMetersPerHour: null,
            MaximumAirflowCubicMetersPerHour: null,
            MaxRampRateCubicMetersPerHourPerMinute: null,
            AllowPulseMode: true,
            RecommendedPulseCycle: TimeSpan.FromMinutes(5),
            AllowedModes: ["MiniVentilation", "TransitionalVentilation", "LongitudinalVentilation"],
            Reasons: ["Stage1 placeholder demand"]);

        return new CoordinatedDemand(
            ventilation,
            new HeatingDemand(null, false, ["Stage1 placeholder demand"]),
            new CoolingDemand(null, false, ["Stage1 placeholder demand"]),
            PriorityMode: "Balanced",
            CoordinationReasons: ["Stage1 placeholder coordinator"]);
    }
}

public sealed class PlaceholderControlSolver : IControlSolver
{
    public IReadOnlyList<ControlCandidate> Solve(
        CoordinatedDemand demand,
        EstimatedEnvironmentState state,
        EquipmentStatusSnapshot equipment)
    {
        var fans = equipment.Fans
            .Select(fan => new FanCommand(fan.FanId, fan.IsRunning, fan.FrequencyPercent))
            .ToArray();
        var inlets = equipment.Inlets
            .Select(inlet => new InletCommand(inlet.InletId, inlet.OpeningPercent))
            .ToArray();

        return
        [
            new ControlCandidate(
                CandidateId: "stage1-pass-through",
                Mode: "ObserveOnly",
                FanCommands: fans,
                InletCommands: inlets,
                CoolingCommands:
                [
                    new CoolingCommand("CoolingLoop", equipment.CoolingEnabled, equipment.CoolingEnabled ? 100 : 0),
                    new CoolingCommand("WetPad", equipment.WetPadEnabled, equipment.WetPadEnabled ? 100 : 0)
                ],
                Score: 0,
                ScoreReasons: ["Stage1 placeholder control candidate"])
        ];
    }
}

public sealed class ApproveFirstCandidateSafetyJudge : ISafetyJudge
{
    public SafetyDecision Evaluate(
        AieccsCycleInput input,
        CoordinatedDemand demand,
        EstimatedEnvironmentState state,
        IReadOnlyList<ControlCandidate> candidates,
        AieccsCycleState? previousState)
    {
        var selected = candidates.FirstOrDefault()
            ?? new ControlCandidate(
                CandidateId: "empty",
                Mode: "NoOp",
                FanCommands: Array.Empty<FanCommand>(),
                InletCommands: Array.Empty<InletCommand>(),
                CoolingCommands: Array.Empty<CoolingCommand>(),
                Score: 0,
                ScoreReasons: ["No candidate available"]);

        var adjusted = ApplyCoolingConstraints(input, demand, state, selected, previousState);
        var decision = new ControlDecision(
            adjusted.Mode,
            adjusted.FanCommands,
            adjusted.InletCommands,
            adjusted.CoolingCommands,
            adjusted.Score,
            adjusted.ScoreReasons);

        return new SafetyDecision(true, decision, ["Stage1 safety judge approved constrained candidate"]);
    }

    private static ControlCandidate ApplyCoolingConstraints(
        AieccsCycleInput input,
        CoordinatedDemand demand,
        EstimatedEnvironmentState state,
        ControlCandidate candidate,
        AieccsCycleState? previousState)
    {
        var coolingConstraints = input.ControlParameters?.CoolingConstraints ?? AieccsControlParameters.Default.CoolingConstraints;
        var reasons = candidate.ScoreReasons.ToList();
        var fanCommands = candidate.FanCommands.ToArray();
        var inletCommands = candidate.InletCommands.ToArray();
        var coolingCommands = candidate.CoolingCommands.ToArray();

        coolingCommands = EnforceMinimumCoolingHold(coolingCommands, previousState?.CoolingConstraintState, coolingConstraints, reasons);
        coolingCommands = SuppressWetPadUnderHighHumidity(coolingCommands, state.IndoorHumidityPercent, coolingConstraints, reasons);
        (fanCommands, inletCommands, coolingCommands) = EnsureWetPadVentilationLinkage(fanCommands, inletCommands, coolingCommands, coolingConstraints, reasons);

        var mode = candidate.Mode;
        if (coolingCommands.Any(command => command.Enabled))
        {
            mode = mode.Contains("Cooling", StringComparison.Ordinal) ? mode : $"{mode}+Cooling";
        }
        else
        {
            mode = mode.Replace("+Cooling", string.Empty, StringComparison.Ordinal);
        }

        return candidate with
        {
            Mode = mode,
            FanCommands = fanCommands,
            InletCommands = inletCommands,
            CoolingCommands = coolingCommands,
            ScoreReasons = reasons
        };
    }

    private static CoolingCommand[] EnforceMinimumCoolingHold(
        CoolingCommand[] coolingCommands,
        CoolingConstraintState? constraintState,
        CoolingConstraintParameters coolingConstraints,
        List<string> reasons)
    {
        if (constraintState is null)
        {
            return coolingCommands;
        }

        return coolingCommands
            .Select(command =>
            {
                if (string.Equals(command.DeviceId, "CoolingLoop", StringComparison.Ordinal)
                    && constraintState.CoolingLoopEnabled
                    && constraintState.CoolingLoopHoldCycles < coolingConstraints.MinimumEnabledHoldCycles
                    && !command.Enabled)
                {
                    reasons.Add("Cooling loop kept on to satisfy minimum enabled hold cycles");
                    return command with { Enabled = true, IntensityPercent = Math.Max(command.IntensityPercent ?? 0, 35) };
                }

                if (string.Equals(command.DeviceId, "WetPad", StringComparison.Ordinal)
                    && constraintState.WetPadEnabled
                    && constraintState.WetPadHoldCycles < coolingConstraints.MinimumEnabledHoldCycles
                    && !command.Enabled)
                {
                    reasons.Add("Wet pad kept on to satisfy minimum enabled hold cycles");
                    return command with { Enabled = true, IntensityPercent = Math.Max(command.IntensityPercent ?? 0, 35) };
                }

                return command;
            })
            .ToArray();
    }

    private static CoolingCommand[] SuppressWetPadUnderHighHumidity(
        CoolingCommand[] coolingCommands,
        double? indoorHumidityPercent,
        CoolingConstraintParameters coolingConstraints,
        List<string> reasons)
    {
        if (indoorHumidityPercent is null || indoorHumidityPercent.Value < coolingConstraints.WetPadHumiditySuppressionPercent)
        {
            return coolingCommands;
        }

        return coolingCommands
            .Select(command =>
            {
                if (!string.Equals(command.DeviceId, "WetPad", StringComparison.Ordinal))
                {
                    return command;
                }

                if (command.Enabled)
                {
                    reasons.Add("Wet pad suppressed because indoor humidity is too high");
                }

                return command with { Enabled = false, IntensityPercent = 0 };
            })
            .ToArray();
    }

    private static (FanCommand[] FanCommands, InletCommand[] InletCommands, CoolingCommand[] CoolingCommands) EnsureWetPadVentilationLinkage(
        FanCommand[] fanCommands,
        InletCommand[] inletCommands,
        CoolingCommand[] coolingCommands,
        CoolingConstraintParameters coolingConstraints,
        List<string> reasons)
    {
        var wetPadEnabled = coolingCommands.Any(command =>
            string.Equals(command.DeviceId, "WetPad", StringComparison.Ordinal)
            && command.Enabled);
        if (!wetPadEnabled)
        {
            return (fanCommands, inletCommands, coolingCommands);
        }

        var runningFanCount = fanCommands.Count(command => command.ShouldRun);
        if (runningFanCount == 0 && fanCommands.Length > 0)
        {
            fanCommands[0] = fanCommands[0] with
            {
                ShouldRun = true,
                FrequencyPercent = Math.Max(fanCommands[0].FrequencyPercent ?? 0, coolingConstraints.WetPadMinimumFanFrequencyPercent)
            };
            reasons.Add("Wet pad linked with effective ventilation by forcing one fan on");
        }

        inletCommands = inletCommands
            .Select(command => command with
            {
                OpeningPercent = Math.Max(command.OpeningPercent ?? 0, coolingConstraints.WetPadMinimumInletOpeningPercent)
            })
            .ToArray();

        return (fanCommands, inletCommands, coolingCommands);
    }
}
