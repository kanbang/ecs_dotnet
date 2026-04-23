using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Decisions.StateMachine;
using Awing.EnvironmentControl.Domain.Runtime.Context;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Runtime.Planning;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

/// <summary>
/// 运行态控制主入口。
/// 当前作为统一单次控制服务的薄包装层保留，便于实时调用方逐步迁移。
/// </summary>
public sealed class EnvironmentController : IEnvironmentController
{
    private readonly IEnvironmentControlService _service;

    public EnvironmentController()
        : this(new EnvironmentControlService())
    {
    }

    public EnvironmentController(IEnvironmentControlService service)
    {
        _service = service;
    }

    public EnvironmentController(
        ContextResolver contextResolver,
        StateMachineDecisionEngine decisionEngine,
        CyclePlanner cyclePlanner,
        PlanMergeService planMergeService)
        : this(new EnvironmentControlService(contextResolver, decisionEngine, cyclePlanner, planMergeService))
    {
    }

    /// <inheritdoc />
    public EnvironmentControlTickResult Tick(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInput input,
        EnvironmentControlState state,
        EnvironmentControlPlannerOptions? options = null) =>
        _service.Tick(configuration, input, state, options);
}
