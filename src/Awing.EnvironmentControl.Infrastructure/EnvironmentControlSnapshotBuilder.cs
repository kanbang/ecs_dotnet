using Awing.EnvironmentControl.Domain.Models;

namespace Awing.EnvironmentControl.Infrastructure;

public sealed class EnvironmentControlSnapshotBuilder
{
    private readonly MarkdownEnvironmentControlDefinitionLoader _definitionLoader = new();
    private readonly LiteDbEnvironmentControlRepository _repository = new();

    public EnvironmentControlSnapshot Build(string markdownPath, string databasePath)
    {
        var definitions = _definitionLoader.Load(markdownPath);
        var collections = _repository.Load(databasePath);
        return new EnvironmentControlSnapshot(markdownPath, databasePath, definitions, collections);
    }
}
