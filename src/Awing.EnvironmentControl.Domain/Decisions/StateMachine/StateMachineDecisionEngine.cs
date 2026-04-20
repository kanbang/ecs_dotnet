using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

using Awing.EnvironmentControl.Domain.Decisions.Shared;

namespace Awing.EnvironmentControl.Domain.Decisions.StateMachine;

/// <summary>
/// 新的面向对象状态机版决策入口。
/// 不修改 legacy DecisionEngine，但也不再依赖它返回数值结果。
/// 本实现将决策拆成：模式识别 -> 风量链路 -> 执行收敛 -> 执行目标映射 -> 状态机解释。
/// </summary>
public sealed class StateMachineDecisionEngine
{
    private readonly StateMachineDesiredModeResolver _desiredModeResolver;
    private readonly StateMachineAirVolumePipeline _airVolumePipeline;
    private readonly StateMachineSelectionResolver _selectionResolver;
    private readonly StateMachineExecutionTargetResolver _executionTargetResolver;
    private readonly VentilationStateMachine _stateMachine;

    public StateMachineDecisionEngine()
        : this(
            new StateMachineDesiredModeResolver(),
            new StateMachineAirVolumePipeline(),
            new StateMachineSelectionResolver(new IncrementalModeTransitionRule()),
            new StateMachineExecutionTargetResolver(),
            VentilationStateMachine.CreateDefault())
    {
    }

    internal StateMachineDecisionEngine(
        StateMachineDesiredModeResolver desiredModeResolver,
        StateMachineAirVolumePipeline airVolumePipeline,
        StateMachineSelectionResolver selectionResolver,
        StateMachineExecutionTargetResolver executionTargetResolver,
        VentilationStateMachine stateMachine)
    {
        _desiredModeResolver = desiredModeResolver;
        _airVolumePipeline = airVolumePipeline;
        _selectionResolver = selectionResolver;
        _executionTargetResolver = executionTargetResolver;
        _stateMachine = stateMachine;
    }

    public VentilationDecision Decide(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        ResolvedVentilationContext context)
    {
        var triggeredRules = new List<string>();

        var desiredMode = _desiredModeResolver.Resolve(configuration, snapshot, currentState, context, triggeredRules);
        var airVolume = _airVolumePipeline.Calculate(configuration, snapshot, currentState, context, desiredMode, triggeredRules);
        var requestedExecutionTarget = _executionTargetResolver.Resolve(configuration, desiredMode, airVolume.EffectiveDemandAirVolume, context);
        var selection = _selectionResolver.Resolve(
            configuration,
            snapshot,
            currentState,
            context,
            desiredMode,
            airVolume.EffectiveDemandAirVolume,
            requestedExecutionTarget,
            airVolume.MiniTrend);
        var finalExecutionTarget = _executionTargetResolver.Resolve(
            configuration,
            selection.Mode,
            selection.EffectiveDemandAirVolume,
            context,
            selection.LevelName);
        var finalExecutionPhase = ResolveExecutionPhase(
            currentState,
            finalExecutionTarget.Mode,
            finalExecutionTarget.LevelName,
            selection.EffectiveDemandAirVolume);

        var machineContext = new StateMachineDecisionContext(
            configuration,
            snapshot,
            currentState,
            context,
            desiredMode,
            airVolume.BaseAirVolume,
            airVolume.CorrectedAirVolume,
            selection.EffectiveDemandAirVolume,
            triggeredRules,
            selection.MiniTrend,
            requestedExecutionTarget,
            selection.Mode,
            selection.LevelName,
            finalExecutionTarget,
            finalExecutionPhase);
        var interpretation = _stateMachine.Evaluate(machineContext);

        return new VentilationDecision
        {
            Mode = selection.Mode,
            DesiredMode = desiredMode,
            BaseAirVolume = airVolume.BaseAirVolume,
            CorrectedAirVolume = airVolume.CorrectedAirVolume,
            FinalDemandAirVolume = selection.EffectiveDemandAirVolume,
            TargetLevel = selection.LevelName,
            RequestedLevel = selection.RequestedLevelName ?? requestedExecutionTarget.LevelName,
            ExecutionPhase = finalExecutionPhase,
            Reason = StateMachineReasonBuilder.Build(machineContext, interpretation),
            TriggeredRules = triggeredRules,
            MiniTrend = selection.MiniTrend,
            TranMiniAdjustmentTrend = selection.TranMiniAdjustmentTrend,
            LongitudinalAdjustmentTrend = selection.LongitudinalAdjustmentTrend,
            CrossModeTransition = selection.CrossModeTransition,
            ExecutionTarget = finalExecutionTarget
        };
    }

    private static VentilationExecutionPhase ResolveExecutionPhase(
        VentilationControlState currentState,
        VentilationMode mode,
        string? targetLevel,
        double finalDemandAirVolume)
    {
        if (currentState.CurrentMode is null || currentState.CurrentLevel is null)
        {
            return VentilationExecutionPhase.Stabilizing;
        }

        if (currentState.CurrentMode != mode || !string.Equals(currentState.CurrentLevel, targetLevel, StringComparison.Ordinal))
        {
            return VentilationExecutionPhase.Stabilizing;
        }

        if (currentState.PreviousFinalDemandAirVolume is null)
        {
            return VentilationExecutionPhase.Holding;
        }

        var delta = finalDemandAirVolume - currentState.PreviousFinalDemandAirVolume.Value;
        var tolerance = Math.Max(currentState.PreviousFinalDemandAirVolume.Value * 0.01, 1);
        if (delta > tolerance)
        {
            return VentilationExecutionPhase.Upgrading;
        }

        if (delta < -tolerance)
        {
            return VentilationExecutionPhase.Downgrading;
        }

        return VentilationExecutionPhase.Holding;
    }
}

internal sealed record StateMachineDecisionContext(
    EnvironmentControlConfiguration Configuration,
    EnvironmentControlSnapshot Snapshot,
    VentilationControlState CurrentState,
    ResolvedVentilationContext Context,
    VentilationMode DesiredMode,
    double? BaseAirVolume,
    double? CorrectedAirVolume,
    double EffectiveDemandAirVolume,
    IReadOnlyList<string> TriggeredRules,
    MiniVentilationTrendState? MiniTrend,
    VentilationExecutionTarget RequestedExecutionTarget,
    VentilationMode FinalMode,
    string? FinalLevel,
    VentilationExecutionTarget FinalExecutionTarget,
    VentilationExecutionPhase FinalExecutionPhase)
{
    public VentilationMode? CurrentMode => CurrentState.CurrentMode;
    public string? CurrentLevel => CurrentState.CurrentLevel;
}

internal sealed record StateMachineEvaluation(
    string NodeName,
    string TransitionKind,
    string Explanation);
