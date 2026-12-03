using System.Text.Json;
using System.Text.Json.Serialization;

namespace CatgirlStudio.Core;

/// <summary>The persisted scene. The keys of Characters are the character identities.</summary>
public sealed class SceneDraft
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public const string Schema = "catgirl.scene-draft/1";
    public string SchemaVersion { get; init; } = Schema;
    public required string CatalogRef { get; init; }
    public SceneFields Scene { get; init; } = new();
    public Dictionary<string, CharacterDraft> Characters { get; init; } = new(StringComparer.Ordinal);
    public List<string> ActiveCharacterIds { get; init; } = [];
    public List<InteractionDraft> Interactions { get; init; } = [];
    public LegacyScene? Legacy { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; init; }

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

    public IReadOnlyList<string> ValidateIdentity()
    {
        var issues = new List<string>();
        if (Extensions?.ContainsKey("characterCount") == true)
            issues.Add("characterCount is derived from activeCharacterIds and cannot appear in a scene document.");
        var identities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in Characters.Keys)
            if (!ValidId(id)) issues.Add($"characters: invalid character ID '{id}'.");
        foreach (var id in ActiveCharacterIds)
            if (string.IsNullOrEmpty(id) || !Characters.ContainsKey(id) || !identities.Add(id))
                issues.Add($"activeCharacterIds: invalid or repeated character ID '{id}'.");
        identities.Clear();
        foreach (var relation in Interactions)
            if (!ValidId(relation.Id) || !identities.Add(relation.Id))
                issues.Add($"interactions: missing or repeated interaction ID '{relation.Id}'.");
        foreach (var (field, target) in Scene.Targets)
            if (target is null || (target.Kind == "scene" ? target.Id is not null :
                target.Kind is not ("character" or "interaction") || target.Id is null || !ValidId(target.Id)))
                issues.Add($"scene.targets/{field}: the target does not match its declared scope.");
        return issues;
    }

    static bool ValidId(string id) => !string.IsNullOrEmpty(id) && char.IsAsciiLetterOrDigit(id[0]) &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or ':' or '-');

    public void SetActive(IEnumerable<string> characterIds)
    {
        var ids = characterIds.ToList();
        if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Count || ids.Any(id => !Characters.ContainsKey(id)))
            throw new ArgumentException("Active characters must be distinct existing IDs.", nameof(characterIds));
        ActiveCharacterIds.Clear();
        ActiveCharacterIds.AddRange(ids);
        if (ids.Count != 1 && Legacy is { Compatibility: true } legacy) Legacy = legacy with { Compatibility = false };
    }

    public IReadOnlyList<string> ResolveAlias(string input)
    {
        if (Characters.ContainsKey(input)) return [input];
        static string Fold(string value) => string.Concat(value.Trim(' ', '\t', '\r', '\n')
            .Select(c => c is >= 'A' and <= 'Z' ? char.ToLowerInvariant(c) : c));
        var alias = Fold(input);
        if (alias.Length == 0) return [];
        return Characters.Where(row => row.Value.Alias is { } name &&
                string.Equals(Fold(name), alias, StringComparison.Ordinal))
            .Select(row => row.Key).Order(StringComparer.Ordinal).ToList();
    }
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

    public void Select(string? next)
    {
        if (next == ActionId) return;
        if (ActionId is { } old && Action2Id is { } complement)
            (RetainedAction2 ??= new(StringComparer.Ordinal))[old] = complement;
        ActionId = next;
        Action2Id = next is null ? null : RetainedAction2?.GetValueOrDefault(next);
    }

    public void SelectComplement(string? next)
    {
        Action2Id = next;
        if (ActionId is { } action && next is null) RetainedAction2?.Remove(action);
    }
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

    public void SelectType(string next)
    {
        if (next == TypeId) return;
        if (Response is { } answer) (RetainedResponses ??= new(StringComparer.Ordinal))[TypeId] = answer;
        TypeId = next;
        Response = RetainedResponses?.GetValueOrDefault(next);
    }

    public void SelectResponse(string? next)
    {
        Response = next is null ? null : new InteractionResponse { TypeId = next };
        if (next is null) RetainedResponses?.Remove(TypeId);
    }
}

public sealed class InteractionResponse
{
    public required string TypeId { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; init; }
}
