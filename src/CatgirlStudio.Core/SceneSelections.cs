using System.Text.Json;

namespace CatgirlStudio.Core;

/// <summary>Projects independently scoped scene data onto the existing Studio selection.</summary>
public sealed class SceneSelections(PromptEngine engine)
{
    public const string BaseCatalogRef = "expansion-02:d540ab7061a00577d87d823a8fb120ad19eaa4e9";
    static readonly HashSet<string> Global = new(StringComparer.Ordinal)
    {
        "format", "background", "focus", "camera", "style", "palette", "sceneLighting",
        "coastalWeather", "beachProps", "sceneAccentColor"
    };

    public PromptEngine Engine => engine;
    public static bool IsGlobal(string name) => Global.Contains(name);
    public static bool IsOutfit(string name) => name.StartsWith("outfit.", StringComparison.Ordinal);
    public static bool IsLocked(HashSet<string> locks, string key)
    {
        var parts = key.Split('.', 3);
        var path = IsOutfit(key) && key != "outfit.mode"
            ? $"outfit.slots.{parts[1]}." + (parts.Length == 2 ? "pieceId" : "properties." + parts[2])
            : key is "pose" or "prefabId" ? "pose.prefabId"
            : key == OutfitEngine.Var || IsOutfit(key) || key.StartsWith("action.", StringComparison.Ordinal)
                ? key : "attributes." + key;
        return locks.Any(value => value == key || value == path || path.StartsWith(value + ".", StringComparison.Ordinal) ||
            path.StartsWith("outfit", StringComparison.Ordinal) && value.StartsWith(path + ".", StringComparison.Ordinal));
    }

    public SceneDraft FromLegacy(JsonElement root, string catalogRef)
    {
        var source = root.TryGetProperty("selection", out var wrapped) ? wrapped : root;
        var selection = Selection.FromJson(source, engine);
        var draft = new SceneDraft { CatalogRef = catalogRef, Legacy = new(root.Clone(), true, BaseCatalogRef) };
        var character = AddCharacter(draft, selection);
        var accent = selection.Values.GetValueOrDefault("accentColor") ?? engine.Catalog.Vars["accentColor"].Default;
        if (accent is not null) draft.Scene.Attributes["sceneAccentColor"] = JsonSerializer.SerializeToElement(accent);
        if ((root.TryGetProperty("locks", out var locks) || source.TryGetProperty("locks", out locks)) && locks.ValueKind == JsonValueKind.Array)
            foreach (var value in locks.EnumerateArray())
                if (value.ValueKind == JsonValueKind.String && value.GetString() is { } key)
                    (IsGlobal(key) ? draft.Scene.Locks : character.Locks).Add(key);
        if (root.TryGetProperty("reference", out var reference) && reference.ValueKind == JsonValueKind.String)
            character.References = JsonSerializer.SerializeToElement(new[] { reference.GetString()! });
        else if (root.TryGetProperty("references", out var references) &&
            references.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            character.References = references.Clone();
        else if (source.TryGetProperty("references", out references) && references.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            character.References = references.Clone();
        return draft;
    }

    public CharacterDraft AddCharacter(SceneDraft draft, Selection? migrated = null, bool activate = true)
    {
        var id = Guid.NewGuid().ToString("N");
        var character = new CharacterDraft();
        draft.Characters.Add(id, character);
        var selection = migrated ?? engine.DefaultSelection();
        CaptureCharacter(character, selection);
        if (migrated is not null) CaptureScene(draft, selection);
        if (activate) draft.ActiveCharacterIds.Add(id);
        return character;
    }

    public Selection ForScene(SceneDraft draft, ICollection<string>? issues = null)
    {
        var selection = engine.DefaultSelection();
        ApplyValues(selection, draft.Scene.Attributes, issues, "scene", global: true);
        foreach (var (key, value) in draft.Scene.Custom) selection.Custom[key] = value;
        return selection;
    }

    public Selection ForCharacter(SceneDraft draft, string id, ICollection<string>? issues = null)
    {
        var character = draft.Characters[id];
        var selection = ForScene(draft);
        if (character.Pose?.PrefabId is { } prefab)
        {
            selection.PrefabId = prefab;
            if (engine.Catalog.Prefabs.All(p => p.Id != prefab)) issues?.Add($"{id}/prefabId: unknown preset '{prefab}'.");
        }
        ApplyValues(selection, character.Attributes, issues, id);
        var outfit = new Dictionary<string, JsonElement>();
        if (character.Outfit.Mode is { } mode) outfit["outfit.mode"] = JsonSerializer.SerializeToElement(mode);
        foreach (var (slot, value) in character.Outfit.Slots)
        {
            if (value.PieceId is { } piece) outfit["outfit." + slot] = JsonSerializer.SerializeToElement(piece);
            foreach (var (property, propValue) in value.Properties) outfit[$"outfit.{slot}.{property}"] = propValue;
        }
        ApplyValues(selection, outfit, issues, id);
        foreach (var (key, value) in character.Custom) selection.Custom[key] = value;
        return selection;
    }

    void ApplyValues(Selection into, IEnumerable<KeyValuePair<string, JsonElement>> rows,
        ICollection<string>? issues, string context, bool global = false)
    {
        // Older aliases can write several fields. Explicit canonical choices take precedence.
        foreach (var (key, value) in rows.OrderBy(row => IsOutfit(row.Key) || engine.Catalog.Vars.ContainsKey(row.Key)))
        {
            if (key == "sceneAccentColor") continue;
            if (IsGlobal(key) != global)
            {
                issues?.Add($"{context}/{key}: this field belongs to a different scope.");
                continue;
            }
            var raw = value.ValueKind switch
            {
                JsonValueKind.String => (object?)value.GetString(),
                JsonValueKind.Array when value.EnumerateArray().All(v => v.ValueKind == JsonValueKind.String)
                    => value.EnumerateArray().Select(v => v.GetString()!).ToArray(),
                _ => null
            };
            if (!engine.Normalize(key, raw, into) ||
                (raw is string[] wanted && wanted.Length != into.Lists.GetValueOrDefault(key)?.Count))
                issues?.Add($"{context}/{key}: unknown or unsupported selection.");
        }
    }

    static void Capture(Dictionary<string, JsonElement> owner, Selection selection, Func<string, bool> includes, Selection? before)
    {
        foreach (var (key, value) in selection.Values.Where(row => includes(row.Key) &&
                     before?.Values.GetValueOrDefault(row.Key) != row.Value))
            owner[key] = JsonSerializer.SerializeToElement(value);
        foreach (var (key, list) in selection.Lists.Where(row => includes(row.Key)))
            if (before?.Lists.GetValueOrDefault(key)?.SequenceEqual(list) != true)
                owner[key] = JsonSerializer.SerializeToElement(list);
    }

    static void CaptureCustom(Dictionary<string, string> owner, Selection selection, Func<string, bool> includes, Selection? before)
    {
        foreach (var key in owner.Keys.Where(key => includes(key) && !selection.Custom.ContainsKey(key) &&
                     (before is null || before.Custom.ContainsKey(key))).ToList()) owner.Remove(key);
        foreach (var (key, value) in selection.Custom.Where(row => includes(row.Key) &&
                     before?.Custom.GetValueOrDefault(row.Key) != row.Value)) owner[key] = value;
    }

    public static void CaptureScene(SceneDraft draft, Selection selection, Selection? before = null)
    {
        Capture(draft.Scene.Attributes, selection, IsGlobal, before);
        CaptureCustom(draft.Scene.Custom, selection, IsGlobal, before);
    }

    public static void CaptureCharacter(CharacterDraft character, Selection selection, Selection? before = null)
    {
        if (before?.PrefabId != selection.PrefabId) character.Pose = new(selection.PrefabId);
        Capture(character.Attributes, selection, key => !IsGlobal(key) && !IsOutfit(key), before);
        foreach (var (key, value) in selection.Values.Where(row => IsOutfit(row.Key) &&
                     before?.Values.GetValueOrDefault(row.Key) != row.Value))
        {
            var path = key.Split('.', 3);
            if (key == "outfit.mode")
            {
                character.Outfit.Mode = value;
                continue;
            }
            if (!character.Outfit.Slots.TryGetValue(path[1], out var slot))
                character.Outfit.Slots.Add(path[1], slot = new());
            if (path.Length == 2) slot.PieceId = value;
            else slot.Properties[path[2]] = JsonSerializer.SerializeToElement(value);
        }
        CaptureCustom(character.Custom, selection, key => !IsGlobal(key), before);
    }

    public IReadOnlyList<string> CopyAppearance(SceneDraft draft, string sourceId, string targetId, IEnumerable<string> fields)
    {
        var source = draft.Characters[sourceId];
        var target = draft.Characters[targetId];
        var selected = ForCharacter(draft, sourceId);
        var copied = new List<string>();
        foreach (var key in fields.Distinct())
        {
            if (!engine.Catalog.Vars.TryGetValue(key, out var field) || !field.Identity || IsLocked(target.Locks, key))
                continue;
            var value = selected.Values.GetValueOrDefault(key) ?? (field.SceneOnly ? field.Default : null);
            if (value is null) continue;
            target.Attributes[key] = JsonSerializer.SerializeToElement(value);
            if (selected.Custom.TryGetValue(key, out var text)) target.Custom[key] = text;
            else target.Custom.Remove(key);
            copied.Add(key);
        }
        if (copied.Count > 0 && draft.Legacy is { Compatibility: true } legacy)
            draft.Legacy = legacy with { Compatibility = false };
        return copied;
    }

    public void ApplyPreset(SceneDraft draft, string? characterId, string prefabId)
    {
        var prefab = engine.FindPrefab(prefabId);
        if (prefab.Id != prefabId) throw new ArgumentException("Unknown preset.", nameof(prefabId));
        var before = characterId is null ? ForScene(draft) : ForCharacter(draft, characterId);
        var selection = before.Clone();
        var locks = characterId is null ? draft.Scene.Locks : draft.Characters[characterId].Locks;
        foreach (var (name, value) in prefab.Defaults)
            if (IsGlobal(name) == (characterId is null) && !IsLocked(locks, name) &&
                engine.Catalog.Vars.GetValueOrDefault(name)?.Identity != true &&
                !(name == OutfitEngine.Var && locks.Overlaps(["outfit.mode", "outfit.full"])))
                engine.ApplyDefault(name, value, selection);
        if (characterId is null) CaptureScene(draft, selection, before);
        else
        {
            if (!IsLocked(locks, "pose") && !IsLocked(locks, "prefabId")) selection.PrefabId = prefabId;
            CaptureCharacter(draft.Characters[characterId], selection, before);
        }
    }
}
