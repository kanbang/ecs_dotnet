using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

using Awing.EnvironmentControl.Domain.Decisions.Shared;

namespace Awing.EnvironmentControl.Domain.Decisions.StateMachine;

/// <summary>
/// 面向对象的状态机版决策入口。
/// 决策流程拆成：模式识别 -> 风量链路 -> 执行收敛 -> 执行目标映射 -> 状态机解释。
/// </summary>
public sealed class StateMachineDecisionEngine
{
    private readonly StateMachineDesiredModeResolver _desiredModeResolver;
    private readonly StateMachineAirVolumePipeline _airVolumePipeline;
    private readonly StateMachineSelectionResolver _selectionResolver;
    private readonly StateMachineExecutionTargetResolver _executionTargetResolver;
    private readonly VentilationStateMachine _stateMachine;

    /// <summary>
    /// 使用默认链路组件创建决策引擎。
    /// 默认链路覆盖“期望模式 -> 风量 -> 执行收敛 -> 执行目标 -> 状态机解释”。
    /// </summary>
    public StateMachineDecisionEngine()
        : this(
            new StateMachineDesiredModeResolver(),
            new StateMachineAirVolumePipeline(),
            new StateMachineSelectionResolver(new IncrementalModeTransitionRule()),
            new StateMachineExecutionTargetResolver(),
            VentilationStateMachine.CreateDefault())
    {
    }

    /// <summary>
    /// 允许测试或装配层替换决策链中的子服务。
    /// </summary>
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

    /// <summary>
    /// 对当前快照执行一次完整决策。
    /// 结果同时保留期望模式、最终模式、风量中间值与执行目标，供规划层和审阅层继续消费。
    /// </summary>
    public VentilationDecision Decide(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput input,
        VentilationControlState currentState,
        ResolvedVentilationContext context)
    {
        var triggeredRules = new List<string>();

        var desiredMode = _desiredModeResolver.Resolve(configuration, input, currentState, context, triggeredRules);
        var airVolume = _airVolumePipeline.Calculate(configuration, input, currentState, context, desiredMode, triggeredRules);
        var requestedExecutionTarget = _executionTargetResolver.Resolve(configuration, desiredMode, airVolume.ConstrainedDemandAirVolume, context);
        var selection = _selectionResolver.Resolve(
            configuration,
            input,
            currentState,
            context,
            desiredMode,
            airVolume.ConstrainedDemandAirVolume,
            requestedExecutionTarget,
            airVolume.MiniTrend);
        var finalExecutionTarget = _executionTargetResolver.Resolve(
            configuration,
            selection.Mode,
            selection.SelectedDemandAirVolume,
            context,
            selection.LevelName);
        var finalExecutionPhase = ResolveExecutionPhase(
            currentState,
            finalExecutionTarget.Mode,
            finalExecutionTarget.LevelName,
            selection.SelectedDemandAirVolume);

        var machineContext = new StateMachineDecisionContext(
            configuration,
            input,
            currentState,
            context,
            desiredMode,
            airVolume.BaseAirVolume,
            airVolume.RawDemandAirVolume,
            airVolume.CorrectedAirVolume,
            airVolume.ConstrainedDemandAirVolume,
            selection.SelectedDemandAirVolume,
            finalExecutionTarget.PlannedAirVolume,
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
            RawDemandAirVolume = airVolume.RawDemandAirVolume,
            CorrectedAirVolume = airVolume.CorrectedAirVolume,
            ConstrainedDemandAirVolume = airVolume.ConstrainedDemandAirVolume,
            SelectedDemandAirVolume = selection.SelectedDemandAirVolume,
            ExecutedAirVolume = finalExecutionTarget.PlannedAirVolume,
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

    /// <summary>
    /// 根据当前模式/档位和最终需求风量变化推导执行阶段。
    /// 该阶段只表达“增风/减风/保持/稳定”的运行语义，不单独决定模式切换是否允许。
    /// </summary>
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

        if (currentState.PreviousDemandAirVolume is null)
        {
            return VentilationExecutionPhase.Holding;
        }

        var delta = finalDemandAirVolume - currentState.PreviousDemandAirVolume.Value;
        var tolerance = Math.Max(currentState.PreviousDemandAirVolume.Value * 0.01, 1);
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

/// <summary>
/// 状态机解释阶段使用的完整上下文。
/// 它把配置、快照、当前状态、风量链路中间值和最终执行目标集中起来，避免状态节点重复回查。
/// </summary>
internal sealed record StateMachineDecisionContext(
    EnvironmentControlConfiguration Configuration,
    EnvironmentControlInput Input,
    VentilationControlState CurrentState,
    ResolvedVentilationContext Context,
    VentilationMode DesiredMode,
    double? BaseAirVolume,
    double? RawDemandAirVolume,
    double? CorrectedAirVolume,
    double ConstrainedDemandAirVolume,
    double SelectedDemandAirVolume,
    double ExecutedAirVolume,
    IReadOnlyList<string> TriggeredRules,
    MiniVentilationTrendState? MiniTrend,
    VentilationExecutionTarget RequestedExecutionTarget,
    VentilationMode FinalMode,
    string? FinalLevel,
    VentilationExecutionTarget FinalExecutionTarget,
    VentilationExecutionPhase FinalExecutionPhase)
{
    /// <summary>
    /// 当前运行模式的快捷访问方式。
    /// </summary>
    public VentilationMode? CurrentMode => CurrentState.CurrentMode;

    /// <summary>
    /// 当前执行档位的快捷访问方式。
    /// </summary>
    public string? CurrentLevel => CurrentState.CurrentLevel;
}

/// <summary>
/// 状态机解释结果。
/// NodeName 表示命中的状态节点，TransitionKind 表示本轮切换类型，Explanation 面向日志和 UI 展示。
/// </summary>
internal sealed record StateMachineEvaluation(
    string NodeName,
    string TransitionKind,
    string Explanation);
