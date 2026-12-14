using System.Security.Cryptography;
using System.Text.Json;
using CatgirlsStudio.Core;
using CatgirlsStudio.Engine;

internal static class Expansion25Checks
{
    public static void Run(PromptEngine engine, IReadOnlyDictionary<string, byte[]> files, PackagedCatgirlEngine native,
        List<string> problems, string? output, string? contextReport, string? replayPlan,
        string? historicalBatch, string? consolidationOracle, string? consolidationReport)
    {
        var hashes = files.ToDictionary(row => row.Key, row => Convert.ToHexStringLower(SHA256.HashData(row.Value)));
        var vocabulary = SceneCatalog.Load(files["scene25.json"], engine.Catalog, engine.SelectionRules);
        var reference = SceneCatalog.Reference(hashes);
        var selections = new SceneSelections(engine, native.Studio);
        var composer = new SceneComposer(selections, vocabulary, reference, native.Studio);
        CatgirlEngineChecks.Run(composer, native, problems, historicalBatch);
        if (consolidationOracle is not null)
            StudioDifferentialChecks.Run(composer, consolidationOracle, consolidationReport, problems);
        ContextCoverageChecks.Run(engine, composer, problems, contextReport);
        BodyMorphologyChecks.Run(engine, composer, problems, output);
        Scene252Checks.Run(composer, problems, output, replayPlan);
        var draft = composer.New();
        var a = draft.ActiveCharacterIds.Single();
        var first = draft.Characters[a];
        var second = composer.Selections.AddCharacter(draft);
        var b = draft.ActiveCharacterIds[1];
        var passes = new List<string>();
        void Check(string id, bool pass)
        {
            if (pass) passes.Add(id);
            else problems.Add($"expansion 2.5: {id}");
        }
        static JsonElement Value(string value) => JsonSerializer.SerializeToElement(value);
        void Sample(string name, SceneDraft document, SceneComposition composed)
        {
            if (output is null) return;
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, name + ".json"), document.Serialize());
            File.WriteAllText(Path.Combine(output, name + "-prompt.txt"), composed.Text);
            File.WriteAllText(Path.Combine(output, name + "-effective.json"), JsonSerializer.Serialize(new
            {
                active = document.ActiveCharacterIds, stored = document.Characters.Count,
                actions = composed.EffectiveActions, interactions = composed.EffectiveInteractions,
                responses = composed.EffectiveResponses, attention = composed.EffectiveAttention
            }, SceneDraft.Json));
        }

        first.Alias = "Ayla";
        second.Alias = "Mira";
        first.Pose = new("idle");
        second.Pose = new("idle");
        first.Attributes["idlePose"] = Value("neutral");
        first.Attributes["hairColor"] = Value("honey");
        second.Attributes["hairColor"] = Value("platinum");
        second.Attributes["species"] = Value("human");
        second.Locks.Add("attributes.hairColor");
        first.Action = new ActionDraft { ActionId = "read", Action2Id = "turn-page" };
        draft.Scene.Attributes["format"] = Value("landscape");
        draft.Scene.Attributes["background"] = Value("exp2-beach-white");
        draft.Scene.Attributes["sceneLighting"] = Value("exp2-light-golden");
        draft.Scene.Attributes["camera"] = Value("portrait");
        draft.Scene.Targets["camera"] = new("character", a);
        var exchange = new InteractionDraft { Id = "talk", SourceId = a, TargetId = b, TypeId = "talk-to",
            Response = new() { TypeId = "look-toward-source" } };
        draft.Interactions.Add(exchange);
        var two = composer.Build(draft);
        Check("ui-03 independent character", two.Text.Contains("Participant 1") && two.Text.Contains("Participant 2") &&
            first.Attributes["hairColor"].GetString() != second.Attributes["hairColor"].GetString());
        Check("ui-05 rename preserves target", Rename());
        bool Rename()
        {
            second.Alias = "Renamed {{pose}}";
            return composer.Build(draft).Text == two.Text && exchange.TargetId == b;
        }
        Sample("two", draft, two);

        second.Alias = "  AYLA ";
        Check("ui-06 ambiguous alias", composer.ResolveAlias(draft, "ayla").Count == 2 && composer.ResolveAlias(draft, b).SequenceEqual([b]));
        second.Alias = "Mira";
        var copied = composer.Selections.CopyAppearance(draft, a, b, ["hairColor", "eyeColor", "theme"]);
        Check("ui-04 selective locked copy", copied.SequenceEqual(["eyeColor"]) &&
            second.Attributes["hairColor"].GetString() == "platinum" && second.Action is null);

        composer.Activate(draft, []);
        var zero = composer.Build(draft);
        Check("ui-00 strict scene only", zero.Text.Contains("wide white-sand beach with turquoise water and a clean open horizon") &&
            zero.Text.Contains("low warm golden sunlight with a soft edge light") &&
            !zero.Text.Contains("Participant") && !zero.Text.Contains("Pose:") && !zero.Text.Contains("She wears") &&
            !zero.Text.Contains("portrait distance") && zero.References.Count == 0);
        Check("ui-01 audited reach and unsupported target", zero.SceneFields.Contains("beachProps") &&
            zero.SceneFields.Contains("sceneLighting") && zero.Issues.Any(i => i.Scope == "camera" && i.Kind == SceneIssueKind.Inactive));
        Sample("zero", draft, zero);
        var savedZero = SceneDraft.Parse(draft.Serialize());
        Check("ui-22 suspended JSON round trip", savedZero.ActiveCharacterIds.Count == 0 &&
            savedZero.Characters[b].Locks.Contains("attributes.hairColor") && savedZero.Interactions[0].Response?.TypeId == "look-toward-source");
        composer.Activate(draft, [b]);
        var one = composer.Build(draft);
        Sample("one", draft, one);
        Check("ui-11 inactive endpoints", !one.Text.Contains("speaks to") &&
            one.Issues.Any(i => i.Scope == "interaction/talk" && i.Kind == SceneIssueKind.Inactive));
        composer.Activate(draft, [a, b]);
        Check("ui-02 restore stored values and order", draft.ActiveCharacterIds.SequenceEqual([a, b]) &&
            draft.Characters[a].Action?.Action2Id == "turn-page" && composer.Build(draft).Text.Contains("speaks to"));

        composer.SelectAction(draft, a, "photograph");
        var changedAction = composer.Build(draft);
        Check("ui-07 action domain and retained input", changedAction.Text.Contains("Takes a photograph.") &&
            !changedAction.Text.Contains("Turns a page.") && first.Action.RetainedAction2?["read"] == "turn-page" &&
            vocabulary.Actions.Single(x => x.Id == "photograph").AllowedAction2Ids.SequenceEqual(["adjust-camera"]));
        composer.SelectAction(draft, a, "read");
        Check("ui-08 action complement restore", first.Action.Action2Id == "turn-page" && composer.Build(draft).Text.Contains("Turns a page"));
        composer.SelectAction(draft, a, "walk");
        Check("mapped walk emits for a compatible pose", composer.Build(draft).EffectiveActions?.GetValueOrDefault(a) == "walk");
        first.Action.ActionId = "future-action";
        var unknown = composer.Build(draft);
        Check("ui-20 unknown distinct from invalid", unknown.Valid && unknown.Issues.Any(i => i.Scope == a + "/action" &&
            i.Kind == SceneIssueKind.Unknown) && !unknown.Text.Contains("Walks through"));
        first.Action = null;

        composer.SelectInteractionType(draft, exchange.Id, "wave-to");
        composer.SelectResponse(draft, exchange.Id, "wave-back");
        Check("ui-09 response target context", composer.Build(draft).Text.Contains("Participant 2 waves back."));
        composer.SelectInteractionType(draft, exchange.Id, "point-out");
        Check("ui-09 response remains stored", exchange.RetainedResponses?["wave-to"].TypeId == "wave-back" &&
            !composer.Build(draft).Text.Contains("waves back"));
        composer.SelectInteractionType(draft, exchange.Id, "wave-to");
        composer.SelectResponse(draft, exchange.Id, "look-toward-source");
        var reverse = new InteractionDraft { Id = "reverse", SourceId = b, TargetId = a, TypeId = "talk-to" };
        draft.Interactions.Add(reverse);
        var reciprocal = composer.Build(draft);
        Check("ui-10 directional independence", reciprocal.EffectiveInteractions?.Count == 2 &&
            reciprocal.Text.Contains("Participant 1 waves to Participant 2") && reciprocal.Text.Contains("Participant 2 speaks to Participant 1"));
        first.Action = new ActionDraft { ActionId = "read", Action2Id = "turn-page" };
        var conflict = composer.Build(draft);
        Sample("conflict", draft, conflict);
        Check("declared resource conflict removes both claims", !conflict.Valid && !conflict.Text.Contains("Turns a page") &&
            !conflict.Text.Contains("waves to") && conflict.Text.Contains("speaks to"));
        first.Action = null;

        var three = composer.Selections.AddCharacter(draft);
        three.Alias = "Kira";
        var n = composer.Build(draft);
        Sample("three", draft, n);
        Check("ui-12 core is N", n.Valid && n.Text.Contains("Participant 3") && draft.Characters.Count == 3);
        composer.Activate(draft, [b, a]);
        Check("ui-13 variant retains third", SceneDraft.Parse(draft.Serialize()).Characters.Count == 3 &&
            SceneDraft.Parse(draft.Serialize()).ActiveCharacterIds.SequenceEqual([b, a]));
        draft.ActiveCharacterIds.Add(a);
        Check("ui-23 derived count rejects duplicate", !composer.Build(draft).Valid);
        draft.ActiveCharacterIds.RemoveAt(draft.ActiveCharacterIds.Count - 1);
        composer.Activate(draft, [a, b]);
        draft.Interactions.Clear();
        first.Outfit.Mode = "ready";
        first.Outfit.Slots["full"] = new SceneOutfitSlot { PieceId = "exp2-bikini-classic" };
        second.Outfit.Mode = "ready";
        var beforeB = composer.Selections.ForCharacter(draft, b);
        var isolated = composer.Build(draft).Text.Split("Participant 2")[1];
        Check("ui-15 scoped wardrobe", composer.Build(draft).Text.Contains("Adult swimwear") && !isolated.Contains("Adult swimwear") &&
            isolated.Contains("Modest, non-revealing"));
        first.Locks.Add("outfit.slots.legs.pieceId");
        Sample("locked-covered", draft, composer.Build(draft));
        draft.Scene.Locks.Add("attributes.background");
        composer.Selections.ApplyPreset(draft, null, "exp2-pf-bikini-custom");
        composer.Selections.ApplyPreset(draft, b, "exp2-pf-bikini-custom");
        Check("ui-14 and ui-17 preset scope", draft.Scene.Attributes["background"].GetString() == "exp2-beach-white" &&
            first.Outfit.Slots["full"].PieceId == "exp2-bikini-classic" &&
            composer.Selections.ForCharacter(draft, b).Values["outfit.full"] != beforeB.Values["outfit.full"]);

        var legacy = engine.DefaultSelection("idle");
        legacy.Values["outfit.full"] = "camijamas";
        using var raw = JsonDocument.Parse(legacy.ToJson().ToJsonString());
        var migrated = composer.Selections.FromLegacy(raw.RootElement, composer.CatalogRef);
        Check("ui-16 legacy prompt equality", composer.Build(migrated).Text == engine.Build(legacy).Text &&
            SceneDraft.Parse(migrated.Serialize()).ActiveCharacterIds.SequenceEqual(migrated.ActiveCharacterIds));
        Sample("legacy-migrated", migrated, composer.Build(migrated));

        if (output is not null)
            File.WriteAllText(Path.Combine(output, "core-checks.json"), JsonSerializer.Serialize(new
            {
                hashes, composer.CatalogRef, passes, expectedInstanceCounts = new { first = "2", second = "2" }
            }, SceneDraft.Json));
        Console.WriteLine($"Scene 2.5 focused Core checks: {passes.Count} passed");
    }
}
