using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Decisions.StateMachine;
using Awing.EnvironmentControl.Domain.Runtime.Context;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Runtime.Planning;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 内部组合器，不直接作为对外入口。
/// 负责固定规划主链：ContextResolver -> StateMachineDecisionEngine -> CyclePlanner -> PlanMergeService。
/// </summary>
internal sealed class EnvironmentControlComposer
{
    private readonly ContextResolver _contextResolver;
    private readonly StateMachineDecisionEngine _decisionEngine;
    private readonly CyclePlanner _cyclePlanner;
    private readonly PlanMergeService _planMergeService;

    public EnvironmentControlComposer(
        ContextResolver contextResolver,
        StateMachineDecisionEngine decisionEngine,
        CyclePlanner cyclePlanner,
        PlanMergeService planMergeService)
    {
        _contextResolver = contextResolver;
        _decisionEngine = decisionEngine;
        _cyclePlanner = cyclePlanner;
        _planMergeService = planMergeService;
    }

    /// <summary>
    /// 组合一次完整规划结果。
    /// 这里只产出规划态结果，不处理运行态投影，例如 StateAfter、TickResult、Events。
    /// </summary>
    public EnvironmentControlComposerResult Compose(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlSnapshot snapshot,
        VentilationControlState currentState,
        VentilationPlan? currentPlan,
        EnvironmentControlPlannerOptions options)
    {
        var context = _contextResolver.Resolve(configuration, snapshot, options);
        var decision = _decisionEngine.Decide(configuration, snapshot, currentState, context);
        var nextPlanRevision = Math.Max(currentState.CurrentPlanRevision, currentPlan?.PlanRevision ?? 0) + 1;
        var candidatePlan = _cyclePlanner.BuildCandidatePlan(configuration, snapshot, currentState, decision, options, nextPlanRevision);
        var publishedPlan = _planMergeService.Merge(configuration, currentPlan, candidatePlan, snapshot.Timestamp, options.FreezeLeadTime);

        return new EnvironmentControlComposerResult(
            context,
            decision,
            candidatePlan,
            publishedPlan);
    }
}

/// <summary>
/// 组合器输出。
/// 同时暴露候选计划与最终发布计划，供上层分别做审阅或运行态投影。
/// </summary>
internal sealed record EnvironmentControlComposerResult(
    ResolvedVentilationContext Context,
    VentilationDecision Decision,
    VentilationPlan CandidatePlan,
    VentilationPlan PublishedPlan);
