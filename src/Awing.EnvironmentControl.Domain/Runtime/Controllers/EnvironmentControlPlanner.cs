using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Decisions.StateMachine;
using Awing.EnvironmentControl.Domain.Runtime.Context;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Runtime.Planning;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 规划态服务。
/// 当前作为统一单次控制服务的薄包装层保留，便于外部调用逐步迁移。
/// </summary>
public sealed class EnvironmentControlPlanner : IEnvironmentControlPlanner
{
    private readonly IEnvironmentControlService _service;

    public EnvironmentControlPlanner()
        : this(new EnvironmentControlService())
    {
    }

    public EnvironmentControlPlanner(IEnvironmentControlService service)
    {
        _service = service;
    }

    public EnvironmentControlPlanner(
        ContextResolver contextResolver,
        StateMachineDecisionEngine decisionEngine,
        CyclePlanner cyclePlanner,
        PlanMergeService planMergeService)
        : this(new EnvironmentControlService(contextResolver, decisionEngine, cyclePlanner, planMergeService))
    {
    }

    /// <inheritdoc />
    public VentilationPlanningResult Plan(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput input,
        VentilationControlState? currentState = null,
        VentilationPlan? currentPlan = null,
        EnvironmentControlPlannerOptions? options = null) =>
        _service.Plan(configuration, input, currentState, currentPlan, options);

    /// <inheritdoc />
#pragma warning disable CS0618
    public VentilationPlanningResult Plan(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlScenario scenario,
        VentilationControlState? currentState = null,
        VentilationPlan? currentPlan = null,
        EnvironmentControlPlannerOptions? options = null) =>
        _service.Plan(configuration, scenario, currentState, currentPlan, options);
#pragma warning restore CS0618
}
