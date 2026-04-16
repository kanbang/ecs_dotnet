using Awing.EnvironmentControl.Domain.Models;
using LiteDB;

namespace Awing.EnvironmentControl.Infrastructure;

public sealed class LiteDbEnvironmentControlRepository
{
    public IReadOnlyList<LiteDbCollectionSnapshot> Load(string databasePath)
    {
        using var database = new LiteDatabase(new ConnectionString
        {
            Filename = databasePath,
            ReadOnly = true,
            Connection = ConnectionType.Shared
        });

        var collections = new List<LiteDbCollectionSnapshot>();
        foreach (var collectionName in database.GetCollectionNames().OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
        {
            var collection = database.GetCollection(collectionName);
            var documents = collection.FindAll().OfType<BsonDocument>().ToList();
            var documentSnapshots = new List<LiteDbDocumentSnapshot>();
            var fieldPaths = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < documents.Count; i++)
            {
                var properties = new List<PropertyValueSnapshot>();
                FlattenDocument(string.Empty, documents[i], properties);
                foreach (var property in properties)
                {
                    fieldPaths.Add(property.Path);
                }

                documentSnapshots.Add(new LiteDbDocumentSnapshot(
                    i + 1,
                    System.Text.Json.JsonSerializer.Serialize(
                        ToPlainObject(documents[i]),
                        new System.Text.Json.JsonSerializerOptions { WriteIndented = true }),
                    properties));
            }

            collections.Add(new LiteDbCollectionSnapshot(collectionName, documentSnapshots.Count, fieldPaths.ToList(), documentSnapshots));
        }

        return collections;
    }

    private static void FlattenDocument(string prefix, BsonDocument document, ICollection<PropertyValueSnapshot> properties)
    {
        foreach (var item in document)
        {
            var nextPath = string.IsNullOrWhiteSpace(prefix) ? item.Key : $"{prefix}.{item.Key}";
            FlattenValue(nextPath, item.Value, properties);
        }
    }

    private static void FlattenValue(string path, BsonValue value, ICollection<PropertyValueSnapshot> properties)
    {
        if (value.IsDocument)
        {
            if (value.AsDocument.Count == 0)
            {
                properties.Add(new PropertyValueSnapshot(path, "Document", "{}"));
                return;
            }

            FlattenDocument(path, value.AsDocument, properties);
            return;
        }

        if (value.IsArray)
        {
            if (value.AsArray.Count == 0)
            {
                properties.Add(new PropertyValueSnapshot(path, "Array", "[]"));
                return;
            }

            for (var i = 0; i < value.AsArray.Count; i++)
            {
                FlattenValue($"{path}[{i}]", value.AsArray[i], properties);
            }

            return;
        }

        properties.Add(new PropertyValueSnapshot(path, value.Type.ToString(), FormatScalar(value)));
    }

    private static string FormatScalar(BsonValue value)
    {
        if (value.IsNull)
        {
            return "null";
        }

        if (value.IsDateTime)
        {
            return value.AsDateTime.ToString("yyyy-MM-dd HH:mm:ss");
        }

        return value.RawValue?.ToString() ?? string.Empty;
    }

    private static object? ToPlainObject(BsonValue value)
    {
        if (value.IsNull)
        {
            return null;
        }

        if (value.IsDocument)
        {
            return value.AsDocument.ToDictionary(item => item.Key, item => ToPlainObject(item.Value));
        }

        if (value.IsArray)
        {
            return value.AsArray.Select(ToPlainObject).ToList();
        }

        if (value.IsDateTime)
        {
            return value.AsDateTime;
        }

        if (value.IsGuid)
        {
            return value.AsGuid;
        }

        return value.RawValue;
    }
}
