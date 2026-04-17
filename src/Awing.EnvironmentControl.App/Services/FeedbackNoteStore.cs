using System.Text.Json;

namespace Awing.EnvironmentControl.App.Services;

public sealed class FeedbackNoteStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;

    public FeedbackNoteStore(string filePath)
    {
        _filePath = filePath;
    }

    public FeedbackNoteDocument Load()
    {
        if (!File.Exists(_filePath))
        {
            return new FeedbackNoteDocument();
        }

        using var stream = File.OpenRead(_filePath);
        return JsonSerializer.Deserialize<FeedbackNoteDocument>(stream, JsonOptions)
            ?? new FeedbackNoteDocument();
    }

    public void Save(FeedbackNoteDocument document)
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

public sealed class FeedbackNoteDocument
{
    public string Content { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; }
}
