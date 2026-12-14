using System.Text.Json;

namespace CatgirlsStudio.Core;

/// <summary>Adapts the Engine's scoped selection and draft edits to Studio's storage model.</summary>
public sealed class SceneSelections(PromptEngine engine, IStudioGraphTransport studioTransport)
{
    private readonly StudioSceneClient studio = new(studioTransport);
    private const string BaseCatalogRef = "expansion-02:d540ab7061a00577d87d823a8fb120ad19eaa4e9";

    public PromptEngine Engine => engine;
    public bool IsGlobalField(string name) => engine.SelectionRules.IsGlobal(name);
    public static bool IsOutfit(string name) => name.StartsWith("outfit.", StringComparison.Ordinal);

    public SceneDraft FromLegacy(JsonElement root, string catalogRef)
    {
        var migrated = StudioSceneClient.ReadDraft(studio.Edit(root, new
        {
            operation = "migrate", characterId = Guid.NewGuid().ToString("N"), sourceCatalogRef = BaseCatalogRef
        }));
        if (migrated.CatalogRef != catalogRef) throw new InvalidDataException("The migrated Studio draft uses an unexpected catalog.");
        return migrated;
    }

    public CharacterDraft AddCharacter(SceneDraft draft)
    {
        var id = Guid.NewGuid().ToString("N");
        var edited = StudioSceneClient.ReadDraft(studio.Edit(draft, new
        {
            operation = "createCharacter", characterId = id, activate = true
        }));
        var added = edited.Characters[id];
        draft.Characters.Add(id, added);
        draft.ActiveCharacterIds.Clear();
        draft.ActiveCharacterIds.AddRange(edited.ActiveCharacterIds);
        draft.Legacy = edited.Legacy;
        return added;
    }

    public Selection ForScene(SceneDraft draft) => studio.SelectionFor(draft, null);
    public Selection ForCharacter(SceneDraft draft, string id) => studio.SelectionFor(draft, id);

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

    public void CaptureScene(SceneDraft draft, Selection selection, Selection? before = null)
    {
        Capture(draft.Scene.Attributes, selection, IsGlobalField, before);
        CaptureCustom(draft.Scene.Custom, selection, IsGlobalField, before);
    }

    public void CaptureCharacter(CharacterDraft character, Selection selection, Selection? before = null)
    {
        if (before?.PrefabId != selection.PrefabId) character.Pose = new(selection.PrefabId);
        Capture(character.Attributes, selection, key => !IsGlobalField(key) && !IsOutfit(key), before);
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
        CaptureCustom(character.Custom, selection, key => !IsGlobalField(key), before);
    }

    public IReadOnlyList<string> CopyAppearance(SceneDraft draft, string sourceId, string targetId, IEnumerable<string> fields)
    {
        var result = studio.Edit(draft, new { operation = "copyAppearance", sourceId, targetId, fields = fields.ToArray() });
        var edited = StudioSceneClient.ReadDraft(result);
        Replace(draft.Characters[targetId].Attributes, edited.Characters[targetId].Attributes);
        Replace(draft.Characters[targetId].Custom, edited.Characters[targetId].Custom);
        draft.Legacy = edited.Legacy;
        return result.GetProperty("report").GetProperty("copied").Deserialize<string[]>(SceneDraft.Json)!;
    }

    public void ApplyPreset(SceneDraft draft, string? characterId, string prefabId)
    {
        var edited = StudioSceneClient.ReadDraft(studio.Edit(draft, new { operation = "applyPrefab", characterId, prefabId }));
        if (characterId is null)
        {
            Replace(draft.Scene.Attributes, edited.Scene.Attributes);
            Replace(draft.Scene.Custom, edited.Scene.Custom);
        }
        else
        {
            var actor = draft.Characters[characterId];
            var updated = edited.Characters[characterId];
            Replace(actor.Attributes, updated.Attributes);
            Replace(actor.Custom, updated.Custom);
            actor.Outfit.Mode = updated.Outfit.Mode;
            Replace(actor.Outfit.Slots, updated.Outfit.Slots);
            actor.Pose = updated.Pose;
        }
        draft.Legacy = edited.Legacy;
    }

    private static void Replace<T>(Dictionary<string, T> destination, Dictionary<string, T> source)
    {
        destination.Clear();
        foreach (var (key, value) in source) destination.Add(key, value);
    }
}
