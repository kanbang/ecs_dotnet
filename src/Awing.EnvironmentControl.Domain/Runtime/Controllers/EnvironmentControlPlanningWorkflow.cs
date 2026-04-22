using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Decisions.StateMachine;
using Awing.EnvironmentControl.Domain.Runtime.Context;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Runtime.Planning;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

internal sealed class EnvironmentControlPlanningWorkflow
{
    private readonly ContextResolver _contextResolver;
    private readonly StateMachineDecisionEngine _decisionEngine;
    private readonly CyclePlanner _cyclePlanner;
    private readonly PlanMergeService _planMergeService;

    public EnvironmentControlPlanningWorkflow(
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

    public EnvironmentControlPlanningWorkflowResult Execute(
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

        return new EnvironmentControlPlanningWorkflowResult(
            context,
            decision,
            candidatePlan,
            publishedPlan);
    }
}

internal sealed record EnvironmentControlPlanningWorkflowResult(
    ResolvedVentilationContext Context,
    VentilationDecision Decision,
    VentilationPlan CandidatePlan,
    VentilationPlan PublishedPlan);
