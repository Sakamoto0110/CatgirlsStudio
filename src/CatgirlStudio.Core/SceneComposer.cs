using System.Text.Json;
using System.Text.RegularExpressions;

namespace CatgirlStudio.Core;

public enum SceneIssueKind { Invalid, Inactive, Unknown }
public sealed record SceneIssue(SceneIssueKind Kind, string Scope, string Detail);
public sealed record SceneReference(string CharacterId, string Asset);
public sealed record SceneComposition(string Text, IReadOnlySet<string> SceneFields,
    IReadOnlyList<SceneIssue> Issues, IReadOnlyList<SceneReference> References, string Document,
    IReadOnlyDictionary<string, string>? EffectiveActions = null,
    IReadOnlyDictionary<string, string>? EffectiveInteractions = null,
    IReadOnlyDictionary<string, string>? EffectiveResponses = null)
{
    public bool Valid => Issues.All(issue => issue.Kind != SceneIssueKind.Invalid);
}

/// <summary>Composes from a private snapshot and applies only declared catalog rules.</summary>
public sealed partial class SceneComposer(SceneSelections selections, SceneCatalog catalog, string catalogRef)
{
    sealed class Effect(string owner, string scope, string id, string text, IEnumerable<(string, string)> resources)
    {
        public string Owner { get; } = owner;
        public string Scope { get; } = scope;
        public string Id { get; } = id;
        public string Text { get; } = text;
        public IEnumerable<(string Owner, string Resource)> Resources { get; } = resources;
        public Effect? Response { get; init; }
        public bool Conflicted { get; set; }
    }
    const string ActorTemplate =
        "{{character}} {{figure}} {{theme}} {{outfitSentence}} {{hairAccessory}} {{accessory}}\n" +
        "{{vibe}} {{outfitModesty}}\nPose: {{pose}}.\nExpression: {{expression}}, {{gaze}}.";
    const string SceneTemplate = "{{format}} {{background}}\n{{focus}} {{camera}}\n{{style}} {{palette}}";
    [GeneratedRegex(@"\{\{(?<field>\w+)\}\}")] private static partial Regex References();

    public SceneSelections Selections => selections;
    public SceneCatalog Catalog => catalog;
    public string CatalogRef => catalogRef;

    public SceneDraft New()
    {
        var draft = new SceneDraft { CatalogRef = catalogRef };
        selections.AddCharacter(draft);
        return draft;
    }

    public SceneComposition Build(SceneDraft draft)
    {
        var json = draft.Serialize();
        draft = SceneDraft.Parse(json);
        var issues = draft.ValidateIdentity().Select(detail => new SceneIssue(SceneIssueKind.Invalid, "scene", detail)).ToList();
        if (draft.CatalogRef != catalogRef)
            issues.Add(new(SceneIssueKind.Invalid, "catalogRef", "The document uses a different catalog revision."));
        if (issues.Count > 0) return new("", new HashSet<string>(), issues.AsReadOnly(), [], json);

        var selected = ReadScene(draft, issues);
        CheckLegacySource(draft.Legacy, issues);
        var active = draft.ActiveCharacterIds;
        var index = active.Select((id, i) => (id, label: $"Participant {i + 1}"))
            .ToDictionary(row => row.id, row => row.label, StringComparer.Ordinal);
        var characters = new Dictionary<string, Selection>(StringComparer.Ordinal);
        foreach (var id in active)
        {
            var problems = new List<string>();
            characters.Add(id, selections.ForCharacter(draft, id, problems));
            issues.AddRange(problems.Select(detail => new SceneIssue(SceneIssueKind.Invalid, id, detail)));
        }
        var references = new List<SceneReference>();
        foreach (var id in active)
            if (draft.Characters[id].References is { } reference)
            {
                if (reference.ValueKind != JsonValueKind.Array ||
                    reference.EnumerateArray().Any(asset => asset.ValueKind != JsonValueKind.String))
                    issues.Add(new(SceneIssueKind.Invalid, id + "/references", "This Studio cannot map the stored reference format."));
                else references.AddRange(reference.EnumerateArray().Select(asset => new SceneReference(id, asset.GetString()!)));
            }
        var fields = new HashSet<string>(StringComparer.Ordinal);
        var blocks = new List<string>();
        var actions = active.Select(id => ReadAction(id, draft.Characters[id], issues)).OfType<Effect>().ToList();
        var relations = draft.Interactions.Select(relation => ReadInteraction(relation, draft, index, issues)).OfType<Effect>().ToList();
        var effects = actions.Concat(relations).Concat(relations.Select(relation => relation.Response).OfType<Effect>());
        foreach (var group in effects.SelectMany(effect => effect.Resources.Distinct().Select(resource => (effect, resource)))
            .GroupBy(row => row.resource).Where(group => group.Count() > 1))
            foreach (var row in group)
            {
                row.effect.Conflicted = true;
                issues.Add(new(SceneIssueKind.Invalid, row.effect.Scope, $"'{group.Key.Resource}' is claimed more than once for {group.Key.Owner}."));
            }
        var effectiveActions = actions.Where(action => !action.Conflicted).ToDictionary(action => action.Owner);
        var effectiveRelations = relations.Where(relation => !relation.Conflicted).ToDictionary(relation => relation.Owner);

        if (active.Count == 1 && draft.Legacy?.Compatibility == true)
        {
            var built = selections.Engine.Build(characters[active[0]]);
            blocks.Add(built.Text);
            fields.UnionWith(built.Used.Where(SceneSelections.IsGlobal));
            if (effectiveActions.TryGetValue(active[0], out var action)) blocks.Add("Action: " + action.Text);
        }
        else
        {
            var scene = ComposeScene(draft, selected, index, effectiveRelations.Keys.ToHashSet(), fields, issues);
            blocks.Add("Scene\n" + scene);
            foreach (var id in active)
            {
                var selection = characters[id];
                var body = selections.Engine.Expand(ActorTemplate, selection, null);
                blocks.Add(index[id] + "\n" + PromptEngine.Tidy(body));
                if (effectiveActions.TryGetValue(id, out var action)) blocks.Add("Action: " + action.Text);
            }
            blocks.Add(active.Count == 0
                ? "Depict an unoccupied environment. Create an original image without text, watermarks or signatures."
                : "Create an original illustration without text, watermarks or signatures.");
        }

        foreach (var relation in relations.Where(relation => !relation.Conflicted))
            blocks.Add(relation.Response is { Conflicted: false } response
                ? relation.Text + " " + response.Text : relation.Text);
        issues.Add(new(SceneIssueKind.Unknown, "scene/CSP", "Studio checks declared applicability. Full scene satisfiability is unknown."));
        return new(string.Join("\n\n", blocks), fields, issues.AsReadOnly(), references.AsReadOnly(), json,
            effectiveActions.ToDictionary(row => row.Key, row => row.Value.Id),
            effectiveRelations.ToDictionary(row => row.Key, row => row.Value.Id),
            effectiveRelations.Where(row => row.Value.Response is { Conflicted: false })
                .ToDictionary(row => row.Key, row => row.Value.Response!.Id));
    }

    void CheckLegacySource(LegacyScene? legacy, List<SceneIssue> issues)
    {
        if (legacy?.Source.ValueKind != JsonValueKind.Object) return;
        var root = legacy.Source;
        if (root.TryGetProperty("selection", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object) root = wrapped;
        if (!root.TryGetProperty("values", out var raw) || raw.ValueKind != JsonValueKind.Object) return;
        foreach (var item in raw.EnumerateObject())
        {
            var value = item.Value.ValueKind switch
            {
                JsonValueKind.String => (object?)item.Value.GetString(),
                JsonValueKind.Array when item.Value.EnumerateArray().All(x => x.ValueKind == JsonValueKind.String)
                    => item.Value.EnumerateArray().Select(x => x.GetString()!).ToArray(),
                _ => null
            };
            var parsed = new Selection();
            if (!selections.Engine.Normalize(item.Name, value, parsed) ||
                (value is string[] ids && ids.Distinct().Count() != parsed.Lists.GetValueOrDefault(item.Name)?.Count))
                issues.Add(new(SceneIssueKind.Unknown, "legacy/" + item.Name, "Unrecognized input is preserved in legacy.source."));
        }
    }

    Selection ReadScene(SceneDraft draft, List<SceneIssue> issues)
    {
        var problems = new List<string>();
        var selected = selections.ForScene(draft, problems);
        issues.AddRange(problems.Select(detail => new SceneIssue(SceneIssueKind.Invalid, "scene", detail)));
        return selected;
    }

    string ComposeScene(SceneDraft draft, Selection scene, Dictionary<string, string> labels,
        HashSet<string> effectiveRelations, HashSet<string> fields, List<SceneIssue> issues)
    {
        string Expand(string text, int depth) => References().Replace(text, match =>
            depth > 8 ? "" : Field(match.Groups["field"].Value, depth + 1));
        string Field(string field, int depth)
        {
            if (!catalog.FieldScopes.TryGetValue(field, out var scope) || scope != "scene")
            {
                issues.Add(new(SceneIssueKind.Invalid, field, "A scene template references a non-scene field."));
                return "";
            }
            fields.Add(field);
            if (field == "sceneAccentColor")
            {
                var value = draft.Scene.Attributes.TryGetValue(field, out var raw) && raw.ValueKind == JsonValueKind.String
                    ? raw.GetString() : null;
                var colors = selections.Engine.Catalog.Lists.GetValueOrDefault("colors");
                if (value is null) return "a neutral color";
                if (ColorWords.IsHex(value)) return ColorWords.Phrase(value);
                if (colors?.FirstOrDefault(row => row.Id == value) is { } color) return color.En;
                issues.Add(new(SceneIssueKind.Invalid, field, $"Unknown scene color '{value}'."));
                return "";
            }
            var background = scene.Values.GetValueOrDefault("background");
            if (catalog.BackgroundFields.TryGetValue(field, out var backgrounds))
                return background is not null && backgrounds.Contains(background) ? selections.Engine.OptionText(field, scene) : "";
            var id = scene.Values.GetValueOrDefault(field);
            if (id is null || !catalog.SceneContext.TryGetValue(field, out var variants) || !variants.TryGetValue(id, out var variant))
            {
                issues.Add(new(SceneIssueKind.Inactive, field, $"'{id}' has no contextual scene text."));
                return "";
            }
            if (variant.ValueKind == JsonValueKind.String) return Expand(variant.GetString()!, depth);
            var text = variant.GetProperty("text").GetString()!;
            var target = draft.Scene.Targets.GetValueOrDefault(field);
            var targetKind = variant.GetProperty("target").GetString();
            if (targetKind == "character" && target is { Kind: "character", Id: { } characterId } && labels.TryGetValue(characterId, out var label))
                return $"{label}: {Expand(text, depth)}";
            if (targetKind == "interaction" && target is { Kind: "interaction", Id: { } relationId } &&
                effectiveRelations.Contains(relationId) &&
                draft.Interactions.FirstOrDefault(r => r.Id == relationId) is { } relation &&
                labels.TryGetValue(relation.SourceId, out var from) && labels.TryGetValue(relation.TargetId, out var to))
                return $"{from} to {to}: {Expand(text, depth)}";
            issues.Add(new(SceneIssueKind.Inactive, field, $"'{id}' requires an explicit active {targetKind} target."));
            return "";
        }
        return PromptEngine.Tidy(Expand(SceneTemplate, 0));
    }

    static bool Requires(SceneDefinition definition, Dictionary<string, string[]> rules, CharacterDraft actor,
        string scope, List<SceneIssue> issues)
    {
        var valid = true;
        foreach (var (field, choices) in rules)
            if (!actor.Attributes.TryGetValue(field, out var value) || value.ValueKind != JsonValueKind.String)
            {
                issues.Add(new(SceneIssueKind.Unknown, scope, $"'{definition.Id}' depends on unresolved field {field}."));
                valid = false;
            }
            else if (!choices.Contains(value.GetString()))
            {
                issues.Add(new(SceneIssueKind.Invalid, scope, $"'{definition.Id}' requires {field} in [{string.Join(", ", choices)}]."));
                valid = false;
            }
        return valid;
    }

    Effect? ReadAction(string id, CharacterDraft actor, List<SceneIssue> issues)
    {
        if (actor.Action is not { } choice) return null;
        if (choice.ActionId is null)
        {
            if (choice.Action2Id is not null) issues.Add(new(SceneIssueKind.Inactive, id + "/action2", "Complement has no main action."));
            return null;
        }
        if (catalog.Actions.FirstOrDefault(x => x.Id == choice.ActionId) is not { } main)
        {
            issues.Add(new(SceneIssueKind.Unknown, id + "/action", $"Unknown action '{choice.ActionId}'."));
            return null;
        }
        if (main.Coverage == "unknown")
        {
            issues.Add(new(SceneIssueKind.Unknown, id + "/action", $"'{main.Id}' has incomplete rule coverage."));
            return null;
        }
        if (!Requires(main, main.Requires, actor, id + "/action", issues)) return null;
        var text = main.Text;
        if (choice.Action2Id is { } complementId)
        {
            if (main.AllowedAction2Ids.Contains(complementId) && catalog.Action2.FirstOrDefault(x => x.Id == complementId) is { } extra)
            {
                text += " " + extra.Text;
            }
            else issues.Add(new(SceneIssueKind.Inactive, id + "/action2", $"'{complementId}' is retained outside the action's domain."));
        }
        else if (choice.RetainedAction2?.Any(row => row.Key != main.Id) == true)
            issues.Add(new(SceneIssueKind.Inactive, id + "/action2", "An earlier action's complement remains stored."));
        return new(id, id + "/action", main.Id, text, main.Resources.Select(resource => (id, resource)).ToArray());
    }

    Effect? ReadInteraction(InteractionDraft relation, SceneDraft draft, Dictionary<string, string> labels,
        List<SceneIssue> issues)
    {
        var scope = "interaction/" + relation.Id;
        if (!draft.Characters.ContainsKey(relation.SourceId) || !draft.Characters.ContainsKey(relation.TargetId) ||
            relation.SourceId == relation.TargetId)
        {
            issues.Add(new(SceneIssueKind.Invalid, scope, "The endpoints must identify distinct stored characters."));
            return null;
        }
        if (!labels.TryGetValue(relation.SourceId, out var source) || !labels.TryGetValue(relation.TargetId, out var target))
        {
            issues.Add(new(SceneIssueKind.Inactive, scope, "An endpoint is suspended."));
            return null;
        }
        if (catalog.InteractionTypes.FirstOrDefault(x => x.Id == relation.TypeId) is not { } definition ||
            definition.Coverage == "unknown")
        {
            issues.Add(new(SceneIssueKind.Unknown, scope, $"Interaction '{relation.TypeId}' has incomplete rule coverage."));
            return null;
        }
        if (!Requires(definition, definition.RequiresSource, draft.Characters[relation.SourceId], scope + "/source", issues) ||
            !Requires(definition, definition.RequiresTarget, draft.Characters[relation.TargetId], scope + "/target", issues)) return null;
        string Bind(string text) => text.Replace("The source", source).Replace("the source", source)
            .Replace("The target", target).Replace("the target", target);
        Effect? responseEffect = null;
        if (relation.Response is { } response)
        {
            var answer = catalog.ResponseTypes.FirstOrDefault(x => x.Id == response.TypeId);
            if (!definition.AllowedResponseIds.Contains(response.TypeId) || answer is null)
                issues.Add(new(SceneIssueKind.Inactive, scope + "/response", $"'{response.TypeId}' is retained outside the response domain."));
            else if (Requires(answer, answer.Requires, draft.Characters[relation.TargetId], scope + "/response", issues))
                responseEffect = new(relation.Id, scope + "/response", answer.Id, Bind(answer.Text),
                    answer.Resources.Select(resource => (relation.TargetId, resource)).ToArray());
        }
        else if (relation.RetainedResponses?.Any(row => row.Key != relation.TypeId) == true)
            issues.Add(new(SceneIssueKind.Inactive, scope + "/response", "An earlier interaction type's response remains stored."));
        var claims = definition.SourceResources.Select(resource => (relation.SourceId, resource))
            .Concat(definition.TargetResources.Select(resource => (relation.TargetId, resource))).ToArray();
        return new(relation.Id, scope, definition.Id, $"Interaction ({source} → {target})\n{Bind(definition.Text)}", claims)
        {
            Response = responseEffect
        };
    }
}
