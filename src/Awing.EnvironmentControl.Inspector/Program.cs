using Awing.EnvironmentControl.Infrastructure;

var root = ResolveWorkspaceRoot(AppContext.BaseDirectory);
var databasePath = Path.Combine(root, "AwingIoT.db");
var repository = new LiteDbEnvironmentControlRepository();
var collections = repository.Load(databasePath);

foreach (var collection in collections)
{
    Console.WriteLine($"[{collection.Name}] Count={collection.DocumentCount}");
    Console.WriteLine($"Fields={string.Join(", ", collection.FieldPaths.Take(20))}");

    foreach (var document in collection.Documents.Take(2))
    {
        Console.WriteLine($"Document #{document.Index}");
        Console.WriteLine(document.Json);
    }

    Console.WriteLine(new string('-', 80));
}

return;

static string ResolveWorkspaceRoot(string current)
{
    var directory = new DirectoryInfo(current);
    while (directory is not null)
    {
        var databasePath = Path.Combine(directory.FullName, "AwingIoT.db");
        if (File.Exists(databasePath))
        {
            return directory.FullName;
        }

        directory = directory.Parent;
    }

    throw new DirectoryNotFoundException("Unable to locate AwingIoT.db from current directory.");
}
