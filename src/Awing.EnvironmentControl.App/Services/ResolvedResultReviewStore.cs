using System.Text.Json;

namespace Awing.EnvironmentControl.App.Services;

public sealed class ResolvedResultReviewStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;

    public ResolvedResultReviewStore(string filePath)
    {
        _filePath = filePath;
    }

    public string FilePath => _filePath;

    public ResolvedResultReviewDocument Load()
    {
        if (!File.Exists(_filePath))
        {
            return new ResolvedResultReviewDocument();
        }

        using var stream = File.OpenRead(_filePath);
        return JsonSerializer.Deserialize<ResolvedResultReviewDocument>(stream, JsonOptions)
            ?? new ResolvedResultReviewDocument();
    }

    public void Save(ResolvedResultReviewDocument document)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var stream = File.Create(_filePath);
        JsonSerializer.Serialize(stream, document, JsonOptions);
    }
}

public sealed class ResolvedResultReviewDocument
{
    public List<ResolvedScenarioReview> Scenarios { get; init; } = [];
}

public sealed class ResolvedScenarioReview
{
    public required string ScenarioKey { get; init; }
    public required string ScenarioSummary { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public List<ResolvedRowReview> Rows { get; init; } = [];
}

public sealed class ResolvedRowReview
{
    public required string ResultKey { get; init; }
    public string Category { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public bool IsVerified { get; set; }
    public string Comment { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; }
}
