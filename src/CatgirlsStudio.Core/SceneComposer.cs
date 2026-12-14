using System.Text.Json;

namespace CatgirlsStudio.Core;

public enum SceneIssueKind { Invalid, Inactive, Unknown }
public sealed record SceneIssue(SceneIssueKind Kind, string Scope, string Detail);
public sealed record SceneReference(string CharacterId, string Asset);
public sealed record SceneAttention(string Kind, string Target, IReadOnlyList<string> Sources);
public sealed record SceneComposition(string Text, IReadOnlySet<string> SceneFields,
    IReadOnlyList<SceneIssue> Issues, IReadOnlyList<SceneReference> References, string Document,
    IReadOnlyDictionary<string, string>? EffectiveActions = null,
    IReadOnlyDictionary<string, string>? EffectiveInteractions = null,
    IReadOnlyDictionary<string, string>? EffectiveResponses = null,
    IReadOnlyDictionary<string, SceneAttention>? EffectiveAttention = null)
{
    public bool Valid => Issues.All(issue => issue.Kind != SceneIssueKind.Invalid);
}

/// <summary>Renders the native scene projection using Studio's prompt templates.</summary>
public sealed class SceneComposer(SceneSelections selections, SceneCatalog catalog, string catalogRef,
    IStudioGraphTransport studioTransport)
{
    private readonly StudioSceneClient studio = new(studioTransport);
    private const string ActorTemplate =
        "{{character}} {{theme}} {{outfitSentence}} {{hairAccessory}} {{accessory}}\n" +
        "{{outfitModesty}}";

    public SceneSelections Selections => selections;
    public SceneCatalog Catalog => catalog;
    public string CatalogRef => catalogRef;

    public SceneDraft New()
    {
        var draft = new SceneDraft { CatalogRef = catalogRef };
        selections.AddCharacter(draft);
        return draft;
    }

    public JsonElement Edit(SceneDraft draft, object request) => studio.Edit(draft, request);

    public SceneDraft UpgradeDraft(SceneDraft draft)
    {
        if (draft.CatalogRef == catalogRef) return draft;
        var updated = StudioSceneClient.ReadDraft(Edit(draft, new { operation = "rebase" }));
        return updated.CatalogRef == draft.CatalogRef ? draft : updated;
    }

    public void Activate(SceneDraft draft, IEnumerable<string> ids)
    {
        var updated = StudioSceneClient.ReadDraft(Edit(draft, new { operation = "activate", activeCharacterIds = ids }));
        draft.ActiveCharacterIds.Clear();
        draft.ActiveCharacterIds.AddRange(updated.ActiveCharacterIds);
        draft.Legacy = updated.Legacy;
    }

    public IReadOnlyList<string> ResolveAlias(SceneDraft draft, string input) =>
        Edit(draft, new { operation = "resolveAlias", input }).GetProperty("report").GetProperty("matches")
            .Deserialize<string[]>(SceneDraft.Json)!;

    public void SelectAction(SceneDraft draft, string characterId, string? next) =>
        UpdateAction(draft, characterId, new { operation = "action", characterId, actionId = next });

    public void SelectActionComplement(SceneDraft draft, string characterId, string? next) =>
        UpdateAction(draft, characterId, new { operation = "action2", characterId, action2Id = next });

    private void UpdateAction(SceneDraft draft, string characterId, object request)
    {
        var updated = StudioSceneClient.ReadDraft(Edit(draft, request));
        var actor = draft.Characters[characterId];
        if (updated.Characters[characterId].Action is { } selected)
        {
            var action = actor.Action ??= new();
            action.ActionId = selected.ActionId;
            action.Action2Id = selected.Action2Id;
            action.RetainedAction2 = selected.RetainedAction2;
        }
        else actor.Action = null;
        draft.Legacy = updated.Legacy;
    }

    public void SelectInteractionType(SceneDraft draft, string interactionId, string typeId) =>
        UpdateInteraction(draft, interactionId, new { operation = "interactionType", interactionId, typeId });

    public void SelectResponse(SceneDraft draft, string interactionId, string? typeId) =>
        UpdateInteraction(draft, interactionId, new { operation = "response", interactionId, typeId });

    private void UpdateInteraction(SceneDraft draft, string interactionId, object request)
    {
        var updated = StudioSceneClient.ReadDraft(Edit(draft, request));
        var relation = draft.Interactions.Single(row => row.Id == interactionId);
        var changed = updated.Interactions.Single(row => row.Id == interactionId);
        relation.TypeId = changed.TypeId;
        relation.Response = changed.Response;
        relation.RetainedResponses = changed.RetainedResponses;
        draft.Legacy = updated.Legacy;
    }

    public SceneComposition Build(SceneDraft draft) => RenderProjection(studio.Project(draft));

    SceneComposition RenderProjection(JsonElement projected)
    {
        var draft = StudioSceneClient.ReadDraft(projected);
        var document = draft.Serialize();
        var issues = projected.GetProperty("issues").EnumerateArray().Select(row =>
            new SceneIssue(Enum.Parse<SceneIssueKind>(row.GetProperty("kind").GetString()!),
                row.GetProperty("scope").GetString()!, row.GetProperty("detail").GetString()!)).ToArray();
        if (!projected.GetProperty("render").GetBoolean()) return new("", new HashSet<string>(), issues, [], document);

        var engine = selections.Engine;
        var actors = projected.GetProperty("actors");
        var fields = projected.GetProperty("sceneFields").Deserialize<HashSet<string>>(SceneDraft.Json)!;
        var references = projected.GetProperty("referenceAssets").Deserialize<SceneReference[]>(SceneDraft.Json)!;
        var actions = projected.GetProperty("effectiveActions").Deserialize<Dictionary<string, string>>(SceneDraft.Json)!;
        var relations = projected.GetProperty("effectiveInteractions").Deserialize<Dictionary<string, string>>(SceneDraft.Json)!;
        var responses = projected.GetProperty("effectiveResponses").Deserialize<Dictionary<string, string>>(SceneDraft.Json)!;
        var attention = projected.GetProperty("effectiveAttention").Deserialize<Dictionary<string, SceneAttention>>(SceneDraft.Json)!;
        var active = draft.ActiveCharacterIds;
        var labels = active.Select((id, i) => (id, label: $"Participant {i + 1}"))
            .ToDictionary(row => row.id, row => row.label, StringComparer.Ordinal);
        var blocks = new List<string>();
        if (projected.GetProperty("legacyCompatibility").GetBoolean())
        {
            var selection = StudioSceneClient.ReadSelection(actors.GetProperty(active.Single()).GetProperty("selection"));
            var legacy = engine.Build(selection);
            blocks.Add(legacy.Text);
            fields.UnionWith(legacy.Used.Where(selections.IsGlobalField));
        }
        else
        {
            var scene = projected.GetProperty("sceneText").GetString()!;
            if (scene.Contains("{{cgeAccentColor}}", StringComparison.Ordinal))
                scene = scene.Replace("{{cgeAccentColor}}", SceneAccent(draft), StringComparison.Ordinal);
            blocks.Add(SceneBlock(scene, active.Count));
            foreach (var id in active)
            {
                var actor = actors.GetProperty(id);
                var selection = StudioSceneClient.ReadSelection(actor.GetProperty("selection"));
                var appearance = StudioSceneClient.ReadSelection(actor.GetProperty("appearanceSelection"));
                var crop = actor.TryGetProperty("cameraCrop", out var frame) ? frame.GetString() : null;
                var template = ActorTemplate;
                if (crop is "portrait" or "waist" or "closeabove" or "knees" && engine.Provider is OutfitEngine wardrobe)
                {
                    var visible = wardrobe.FramedOutfit(appearance, crop);
                    template = template.Replace("{{outfitSentence}}",
                        visible.Length == 0 ? "" : engine.Catalog.Blocks["outfitSentence"].Replace("{{outfit}}", visible));
                    if (crop == "portrait")
                        template = template.Replace("{{character}}",
                            "An adult {{species}} with {{hairColor}} hair in {{hairStyle}}[cat:,| and] {{eyeColor}} eyes[cat: and {{ears}}]. {{eyeShape}} {{faceMark}}");
                }
                var body = PromptEngine.Tidy(engine.Expand(template, appearance, null)).Replace('\n', ' ');
                body = SceneActorContext.SeparatePortableProps(body);
                var plan = actor.GetProperty("pose");
                var poseText = plan.GetProperty("text").GetString()!;
                // Keep a restaged hand plan intact. Only adapt the original editorial gesture.
                if (plan.GetProperty("key").GetString() == "prefabId:ed-lapel" &&
                    poseText == engine.FindPrefab(selection.PrefabId).Pose && engine.Provider is OutfitEngine clothes)
                    poseText = clothes.LapelGesture(appearance, poseText);
                var pose = PromptEngine.Tidy(engine.Expand(poseText, selection, null));
                var expression = SceneActorContext.RenderExpression(actor.GetProperty("expressionMode").GetString()!, engine, selection);
                var gazeMode = actor.GetProperty("gazeMode").GetString()!;
                var gaze = gazeMode == "directed"
                    ? projected.GetProperty("effectiveAttention").GetProperty(id).TryGetProperty("text", out var direction)
                        ? direction.GetString()! : AttentionText(attention[id], labels)
                    : SceneActorContext.RenderGaze(gazeMode, engine, selection);
                var action = actor.GetProperty("actionText").GetString()!;
                var lines = new[] { labels[id], body, ActorLine("Body morphology", BodyMorphology.Describe(engine, selection, crop)),
                    ActorLine("Pose", pose), ActorLine("Expression", expression), ActorLine("Gaze", gaze),
                    ActorLine("Mood", SceneActorContext.Vibe(engine, selection)), ActorLine("Action", action) };
                blocks.Add(string.Join("\n", lines.Where(line => line.Length != 0)));
            }
            blocks.Add(active.Count == 0
                ? "Keep the scene unoccupied. Keep the image free of text, watermarks or signatures."
                : "Keep the image free of text, watermarks or signatures.");
        }
        if (relations.Count > 0)
            blocks.Add("Interactions in the same moment\n" + projected.GetProperty("interactionText").GetString());
        return new(string.Join("\n\n", blocks), fields, issues, references, document, actions, relations, responses, attention);
    }

    string SceneAccent(SceneDraft draft)
    {
        if (!draft.Scene.Attributes.TryGetValue("sceneAccentColor", out var raw)) return "a neutral color";
        var id = raw.ValueKind == JsonValueKind.String ? raw.GetString() : null;
        return ColorWords.IsHex(id) ? ColorWords.Phrase(id!) :
            selections.Engine.Catalog.Lists["colors"].FirstOrDefault(option => option.Id == id)?.En ?? "";
    }

    static string SceneBlock(string scene, int active)
    {
        var frame = active switch
        {
            0 => "Render one continuous unoccupied scene.",
            1 => "Render one continuous scene with exactly one participant.",
            _ => $"Render one continuous scene with exactly {active} participants together in the same frame."
        };
        return "Scene\n" + scene + "\nFrame: " + frame +
            " Show one moment in a single frame without panels, collages or repeated figures. Preserve reflections that belong to the setting.";
    }

    static string AttentionText(SceneAttention attention, IReadOnlyDictionary<string, string> labels) =>
        attention.Kind switch
        {
            "character" => "looking toward " + labels[attention.Target],
            "book" => "looking down at the open book she is holding",
            "camera" => "looking through the viewfinder of her handheld camera",
            _ => ""
        };

    static string ActorLine(string label, string text) => text.Length == 0 ? "" : $"{label}: {text.TrimEnd('.')}.";
}
