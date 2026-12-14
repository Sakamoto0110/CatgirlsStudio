using System.Text.Json;
using System.Text.Json.Serialization;

namespace CatgirlsStudio.Core;

/// <summary>The persisted scene. The keys of Characters are the character identities.</summary>
public sealed class SceneDraft
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public const string Schema = "catgirl.scene-draft/1";
    public string SchemaVersion { get; init; } = Schema;
    public required string CatalogRef { get; set; }
    public SceneFields Scene { get; init; } = new();
    public Dictionary<string, CharacterDraft> Characters { get; init; } = new(StringComparer.Ordinal);
    public List<string> ActiveCharacterIds { get; init; } = [];
    public List<InteractionDraft> Interactions { get; init; } = [];
    public LegacyScene? Legacy { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; set; }

    public string Serialize() => JsonSerializer.Serialize(this, Json);
    public static SceneDraft Parse(string text)
    {
        using var json = JsonDocument.Parse(text);
        if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("schemaVersion", out _))
            throw new JsonException("A versioned scene object is required.");
        var draft = JsonSerializer.Deserialize<SceneDraft>(text, Json) ?? throw new JsonException("A scene object is required.");
        if (draft.SchemaVersion != Schema) throw new JsonException($"Unsupported scene document {draft.SchemaVersion}.");
        if (draft.Scene is null || draft.Characters is null || draft.Characters.Values.Any(c => c is null) ||
            draft.ActiveCharacterIds is null || draft.Interactions is null || draft.Interactions.Any(i => i is null))
            throw new JsonException("The scene contains a missing scope or null record.");
        return draft;
    }
    public SceneDraft Clone() => Parse(Serialize());
}

public sealed class SceneFields
{
    public Dictionary<string, JsonElement> Attributes { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Custom { get; init; } = new(StringComparer.Ordinal);
    public HashSet<string> Locks { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, SceneTarget> Targets { get; init; } = new(StringComparer.Ordinal);
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; set; }
}

public sealed record SceneTarget(string Kind, string? Id = null);
public sealed record LegacyScene(JsonElement Source, bool Compatibility, string? SourceCatalogRef = null);

public sealed class CharacterDraft
{
    public string? Alias { get; set; }
    public Dictionary<string, JsonElement> Attributes { get; init; } = new(StringComparer.Ordinal);
    public SceneOutfit Outfit { get; init; } = new();
    public Dictionary<string, string> Custom { get; init; } = new(StringComparer.Ordinal);
    public ScenePose? Pose { get; set; }
    public ActionDraft? Action { get; set; }
    public HashSet<string> Locks { get; init; } = new(StringComparer.Ordinal);
    public JsonElement? References { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; init; }
}

public sealed record ScenePose(string? PrefabId);

public sealed class SceneOutfit
{
    public string? Mode { get; set; }
    public Dictionary<string, SceneOutfitSlot> Slots { get; init; } = new(StringComparer.Ordinal);
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; init; }
}

public sealed class SceneOutfitSlot
{
    public string? PieceId { get; set; }
    public Dictionary<string, JsonElement> Properties { get; init; } = new(StringComparer.Ordinal);
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; init; }
}

public sealed class ActionDraft
{
    public string? ActionId { get; set; }
    public string? Action2Id { get; set; }
    public Dictionary<string, string>? RetainedAction2 { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; init; }
}

public sealed class InteractionDraft
{
    public required string Id { get; init; }
    public required string SourceId { get; set; }
    public required string TargetId { get; set; }
    public required string TypeId { get; set; }
    public InteractionResponse? Response { get; set; }
    public Dictionary<string, InteractionResponse>? RetainedResponses { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; init; }
}

public sealed class InteractionResponse
{
    public required string TypeId { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; init; }
}
