using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Infrastructure;

namespace Awing.EnvironmentControl.Ecs.Core.Services;

public sealed class EcsConfigurationService
{
    private readonly EnvironmentControlConfigurationRepository _repository = new();

    public EnvironmentControlConfiguration LoadFromDatabase(string databasePath)
    {
        if (!File.Exists(databasePath))
        {
            throw new FileNotFoundException("Unable to locate LiteDB configuration file.", databasePath);
        }

        return _repository.Load(databasePath);
    }
}
