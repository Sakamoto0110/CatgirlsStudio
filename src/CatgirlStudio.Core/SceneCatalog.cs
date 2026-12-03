using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CatgirlStudio.Core;

/// <summary>Studio's reader for the catalog and contextual definitions produced by 2.5-A.</summary>
public sealed class SceneCatalog
{
    public const string Schema = "catgirl.scene-catalog/1";
    public const string PreviousCatalogRef =
        "sha256:0e8faedfe1d6f5a5ac3aba7440940c8c35e4b55cb320d720a81d0a4e12cc8bcf";
    public required string SchemaVersion { get; init; }
    public required Dictionary<string, string> FieldScopes { get; init; }
    public required Dictionary<string, Dictionary<string, JsonElement>> SceneContext { get; init; }
    public required Dictionary<string, string[]> BackgroundFields { get; init; }
    public SceneDefinition[] Actions { get; init; } = [];
    public SceneDefinition[] Action2 { get; init; } = [];
    public SceneDefinition[] InteractionTypes { get; init; } = [];
    public SceneDefinition[] ResponseTypes { get; init; } = [];
    public ScenePreset[] ScenePresets { get; init; } = [];

    public static SceneCatalog Load(byte[] data, Catalog catalog)
    {
        var definitions = JsonSerializer.Deserialize<SceneCatalog>(data, SceneDraft.Json)
            ?? throw new JsonException("The scene catalog is empty.");
        if (definitions.SchemaVersion != Schema) throw new JsonException($"Unsupported scene catalog {definitions.SchemaVersion}.");
        if (!definitions.FieldScopes.Keys.ToHashSet().SetEquals(catalog.Vars.Keys.Append("sceneAccentColor")) ||
            definitions.FieldScopes.Any(row => row.Value != (SceneSelections.IsGlobal(row.Key) ? "scene" : "character")))
            throw new JsonException("The scene field scopes differ from the Studio adapter.");
        var complements = Unique(definitions.Action2, "action2");
        var responses = Unique(definitions.ResponseTypes, "responseTypes");
        _ = Unique(definitions.Actions, "actions");
        _ = Unique(definitions.InteractionTypes, "interactionTypes");
        if (definitions.Actions.SelectMany(x => x.AllowedAction2Ids).Any(id => !complements.Contains(id)) ||
            definitions.InteractionTypes.SelectMany(x => x.AllowedResponseIds).Any(id => !responses.Contains(id)))
            throw new JsonException("An action complement or response is missing from the scene catalog.");
        foreach (var (field, variants) in definitions.SceneContext)
            if (definitions.FieldScopes.GetValueOrDefault(field) != "scene" ||
                !catalog.Vars.TryGetValue(field, out var variable) || variants.Keys.Any(id => variable.Find(id) is null))
                throw new JsonException($"Unknown contextual field or option: {field}.");
        return definitions;
    }

    public static string Reference(IReadOnlyDictionary<string, string> hashes)
    {
        var sorted = string.Concat(hashes.OrderBy(row => row.Key, StringComparer.Ordinal)
            .Select(row => $"{row.Key}={row.Value}\n"));
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sorted)));
    }

    static HashSet<string> Unique(IEnumerable<SceneDefinition> records, string name)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in records)
            if (string.IsNullOrWhiteSpace(row.Id) || !ids.Add(row.Id))
                throw new JsonException($"Missing or duplicate {name} ID: {row.Id}.");
        return ids;
    }
}

public sealed class SceneDefinition
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    public required string Text { get; init; }
    public string[] AllowedAction2Ids { get; init; } = [];
    public string[] AllowedResponseIds { get; init; } = [];
    public string[] Resources { get; init; } = [];
    public string[] SourceResources { get; init; } = [];
    public string[] TargetResources { get; init; } = [];
    public Dictionary<string, string[]> Requires { get; init; } = [];
    public Dictionary<string, string[]> RequiresSource { get; init; } = [];
    public Dictionary<string, string[]> RequiresTarget { get; init; } = [];
    public string? Coverage { get; init; }
}

public sealed class ScenePreset
{
    public required string Id { get; init; }
    public required SceneFields Scene { get; init; }
}
