using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

using Awing.EnvironmentControl.Domain.Decisions.Shared;

namespace Awing.EnvironmentControl.Domain.Decisions.StateMachine;

/// <summary>
/// 显式状态机编排器。
/// 负责根据当前模式挑选状态节点，并解释本轮是同模式收敛还是跨模式逼近。
/// </summary>
internal sealed class VentilationStateMachine
{
    private readonly BootstrapStateNode _bootstrapNode;
    private readonly IReadOnlyDictionary<VentilationMode, IVentilationStateNode> _nodes;

    public VentilationStateMachine(
        BootstrapStateNode bootstrapNode,
        IReadOnlyDictionary<VentilationMode, IVentilationStateNode> nodes)
    {
        _bootstrapNode = bootstrapNode;
        _nodes = nodes;
    }

    public static VentilationStateMachine CreateDefault()
    {
        var stepRule = new IncrementalModeTransitionRule();
        return new VentilationStateMachine(
            new BootstrapStateNode(),
            new Dictionary<VentilationMode, IVentilationStateNode>
            {
                [VentilationMode.MiniVentilation] = new MiniVentilationStateNode(stepRule),
                [VentilationMode.TransitionalVentilation] = new TransitionalVentilationStateNode(stepRule),
                [VentilationMode.LongitudinalVentilation] = new LongitudinalVentilationStateNode(stepRule)
            });
    }

    public StateMachineEvaluation Evaluate(StateMachineDecisionContext context)
    {
        if (context.CurrentMode is null)
        {
            return _bootstrapNode.Evaluate(context);
        }

        return _nodes.TryGetValue(context.CurrentMode.Value, out var node)
            ? node.Evaluate(context)
            : _bootstrapNode.Evaluate(context);
    }
}

internal interface IVentilationStateNode
{
    StateMachineEvaluation Evaluate(StateMachineDecisionContext context);
}

internal sealed class BootstrapStateNode : IVentilationStateNode
{
    public StateMachineEvaluation Evaluate(StateMachineDecisionContext context)
    {
        var explanation = context.DesiredMode == context.FinalMode
            ? $"初始建态直接落到 {context.FinalMode} {context.FinalLevel ?? "-"}。"
            : $"初始建态目标为 {context.DesiredMode}，但首拍先落到 {context.FinalMode} {context.FinalLevel ?? "-"}。";

        return new StateMachineEvaluation(nameof(BootstrapStateNode), "Bootstrap", explanation);
    }
}

internal abstract class VentilationStateNodeBase : IVentilationStateNode
{
    private readonly IncrementalModeTransitionRule _stepRule;

    protected VentilationStateNodeBase(IncrementalModeTransitionRule stepRule)
    {
        _stepRule = stepRule;
    }

    public StateMachineEvaluation Evaluate(StateMachineDecisionContext context)
    {
        if (context.CurrentMode == context.DesiredMode)
        {
            return DescribeSameMode(context);
        }

        var transition = _stepRule.Evaluate(
            context.Configuration,
            context.CurrentMode ?? context.DesiredMode,
            context.CurrentLevel,
            context.DesiredMode);
        return DescribeCrossMode(context, transition);
    }

    protected abstract StateMachineEvaluation DescribeSameMode(StateMachineDecisionContext context);

    protected virtual StateMachineEvaluation DescribeCrossMode(
        StateMachineDecisionContext context,
        IncrementalTransitionResult transition)
    {
        var explanation =
            $"当前模式 {context.CurrentMode}，目标模式 {context.DesiredMode}，按逐步逼近规则下一步应走向 {transition.NextMode} {transition.NextLevel ?? "-"}；" +
            $"本轮最终落到 {context.FinalMode} {context.FinalLevel ?? "-"}。";

        return new StateMachineEvaluation(GetType().Name, "CrossModeTransition", explanation);
    }

    protected static string DescribeLevelDelta(string? currentLevel, string? requestedLevel, string? finalLevel) =>
        $"当前档位 {currentLevel ?? "-"}，请求档位 {requestedLevel ?? "-"}，实际档位 {finalLevel ?? "-"}";
}

internal sealed class MiniVentilationStateNode : VentilationStateNodeBase
{
    public MiniVentilationStateNode(IncrementalModeTransitionRule stepRule)
        : base(stepRule)
    {
    }

    protected override StateMachineEvaluation DescribeSameMode(StateMachineDecisionContext context)
    {
        var explanation =
            $"处于最小通风状态内收敛；{DescribeLevelDelta(context.CurrentLevel, context.RequestedExecutionTarget.LevelName, context.FinalLevel)}；" +
            $"需求风量 {context.EffectiveDemandAirVolume:0.##}。";
        return new StateMachineEvaluation(nameof(MiniVentilationStateNode), "SameModeStabilization", explanation);
    }
}

internal sealed class TransitionalVentilationStateNode : VentilationStateNodeBase
{
    public TransitionalVentilationStateNode(IncrementalModeTransitionRule stepRule)
        : base(stepRule)
    {
    }

    protected override StateMachineEvaluation DescribeSameMode(StateMachineDecisionContext context)
    {
        var explanation =
            $"处于过渡通风状态内收敛；{DescribeLevelDelta(context.CurrentLevel, context.RequestedExecutionTarget.LevelName, context.FinalLevel)}；" +
            $"最终风量 {context.EffectiveDemandAirVolume:0.##}。";
        return new StateMachineEvaluation(nameof(TransitionalVentilationStateNode), "SameModeStabilization", explanation);
    }
}

internal sealed class LongitudinalVentilationStateNode : VentilationStateNodeBase
{
    public LongitudinalVentilationStateNode(IncrementalModeTransitionRule stepRule)
        : base(stepRule)
    {
    }

    protected override StateMachineEvaluation DescribeSameMode(StateMachineDecisionContext context)
    {
        var explanation =
            $"处于纵向通风状态内收敛；{DescribeLevelDelta(context.CurrentLevel, context.RequestedExecutionTarget.LevelName, context.FinalLevel)}；" +
            $"最终风量 {context.EffectiveDemandAirVolume:0.##}。";
        return new StateMachineEvaluation(nameof(LongitudinalVentilationStateNode), "SameModeStabilization", explanation);
    }
}

internal sealed class IncrementalModeTransitionRule
{
    public IncrementalTransitionResult Evaluate(
        EnvironmentControlConfiguration configuration,
        VentilationMode currentMode,
        string? currentLevel,
        VentilationMode desiredMode)
    {
        var next = StepTowardDesiredMode(configuration, currentMode, currentLevel, desiredMode);
        return new IncrementalTransitionResult(next.Mode, next.LevelName);
    }

    private static (VentilationMode Mode, string? LevelName) StepTowardDesiredMode(
        EnvironmentControlConfiguration configuration,
        VentilationMode currentMode,
        string? currentLevel,
        VentilationMode desiredMode)
    {
        if (currentMode == VentilationMode.MiniVentilation && desiredMode == VentilationMode.TransitionalVentilation)
        {
            return (VentilationMode.TransitionalVentilation, VentilationLevelResolver.GetFirstTransitionalLevel(configuration));
        }

        if (currentMode == VentilationMode.TransitionalVentilation && desiredMode == VentilationMode.LongitudinalVentilation)
        {
            var lastTransitionalLevel = VentilationLevelResolver.GetLastTransitionalLevel(configuration);
            var nextLevel = VentilationLevelResolver.ResolveAdjacentTransitionalLevel(configuration, currentLevel, lastTransitionalLevel);
            return string.Equals(nextLevel, currentLevel, StringComparison.Ordinal)
                ? (VentilationMode.LongitudinalVentilation, VentilationLevelResolver.GetFirstLongitudinalLevel(configuration))
                : (VentilationMode.TransitionalVentilation, nextLevel);
        }

        if (currentMode == VentilationMode.LongitudinalVentilation && desiredMode == VentilationMode.TransitionalVentilation)
        {
            var firstLongitudinalLevel = VentilationLevelResolver.GetFirstLongitudinalLevel(configuration);
            var nextLevel = VentilationLevelResolver.ResolveAdjacentLongitudinalLevel(configuration, currentLevel, firstLongitudinalLevel);
            return string.Equals(nextLevel, currentLevel, StringComparison.Ordinal)
                ? (VentilationMode.TransitionalVentilation, VentilationLevelResolver.GetLastTransitionalLevel(configuration))
                : (VentilationMode.LongitudinalVentilation, nextLevel);
        }

        if (currentMode == VentilationMode.TransitionalVentilation && desiredMode == VentilationMode.MiniVentilation)
        {
            var firstTransitionalLevel = VentilationLevelResolver.GetFirstTransitionalLevel(configuration);
            var nextLevel = VentilationLevelResolver.ResolveAdjacentTransitionalLevel(configuration, currentLevel, firstTransitionalLevel);
            return string.Equals(nextLevel, currentLevel, StringComparison.Ordinal)
                ? (VentilationMode.MiniVentilation, null)
                : (VentilationMode.TransitionalVentilation, nextLevel);
        }

        if (currentMode == VentilationMode.MiniVentilation && desiredMode == VentilationMode.LongitudinalVentilation)
        {
            return (VentilationMode.TransitionalVentilation, VentilationLevelResolver.GetFirstTransitionalLevel(configuration));
        }

        if (currentMode == VentilationMode.LongitudinalVentilation && desiredMode == VentilationMode.MiniVentilation)
        {
            return (VentilationMode.LongitudinalVentilation, VentilationLevelResolver.ResolveAdjacentLongitudinalLevel(configuration, currentLevel, VentilationLevelResolver.GetFirstLongitudinalLevel(configuration)));
        }

        return (desiredMode, null);
    }
}

internal sealed record IncrementalTransitionResult(
    VentilationMode NextMode,
    string? NextLevel);
