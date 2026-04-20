using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Controllers;

public interface IEnvironmentController
{
    EnvironmentControlTickResult Tick(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInputFrame input,
        EnvironmentControlState state,
        EnvironmentControlPlannerOptions? options = null);
}
