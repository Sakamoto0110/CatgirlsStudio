using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CatgirlsStudio.Core;

internal static class Scene252Checks
{
    public static void Run(SceneComposer composer, List<string> problems, string? output, string? replayPlan)
    {
        var passed = 0;
        void Check(string name, bool condition)
        {
            if (condition) passed++;
            else problems.Add("scene 2.5.2: " + name);
        }

        var draft = composer.New();
        composer.Selections.AddCharacter(draft);
        var a = draft.ActiveCharacterIds[0];
        var b = draft.ActiveCharacterIds[1];
        foreach (var actor in draft.Characters.Values)
        {
            actor.Pose = new("idle");
            Put(actor.Attributes, "idlePose", "neutral");
            Put(actor.Attributes, "gaze", "viewer");
        }
        Put(draft.Scene.Attributes, "background", "library");
        Put(draft.Scene.Attributes, "format", "landscape");
        Put(draft.Scene.Attributes, "camera", "full");
        var free = composer.Build(draft);
        Check("wide output is free by default", Line(free, "Format") == "Format: Create a horizontal illustration, 1536x1024." &&
            Line(free, "Composition") == "" && !free.Text.Contains("desktop icons", StringComparison.Ordinal));

        // Keep the cast fixed while varying the setting, aspect ratio and composition independently.
        foreach (var background in new[] { "library", "candle-dinner" })
        foreach (var format in new[] { "landscape", "square" })
        {
            var cell = draft.Clone();
            Put(cell.Scene.Attributes, "background", background);
            Put(cell.Scene.Attributes, "format", format);
            var neutral = composer.Build(cell);
            Put(cell.Scene.Attributes, "composition", "wallpaper-right");
            var wallpaper = composer.Build(cell);
            Check($"matrix {background}/{format}: only composition changes", neutral.Valid && wallpaper.Valid &&
                neutral.Text == string.Join('\n', wallpaper.Text.Split('\n').Where(line => !line.StartsWith("Composition: ", StringComparison.Ordinal))) &&
                Line(wallpaper, "Composition").Contains("desktop icons", StringComparison.Ordinal));
        }

        foreach (var previous in new[] { SceneCatalog.PreviousCatalogRef, SceneCatalog.Studio251CatalogRef })
        {
            var old = draft.Clone();
            old.CatalogRef = previous;
            old.Scene.Locks.Add("attributes.format");
            old.Scene.Targets["format"] = new("character", b);
            var original = old.Serialize();
            var upgraded = composer.UpgradeDraft(old);
            Check("migrated wallpaper keeps the old subject and lock", original == old.Serialize() &&
                upgraded.CatalogRef == composer.CatalogRef && upgraded.Scene.Targets["composition"] == old.Scene.Targets["format"] &&
                composer.Selections.Engine.SelectionRules.IsLocked(upgraded.Scene.Locks, "composition") &&
                Line(composer.Build(upgraded), "Composition").Contains("Place Participant 2 in the right third", StringComparison.Ordinal) &&
                composer.UpgradeDraft(upgraded).Serialize() == upgraded.Serialize());
        }

        var reciprocal = draft.Clone();
        reciprocal.Interactions.AddRange([Talk("out", a, b), Talk("back", b, a)]);
        var conversation = composer.Build(reciprocal);
        Check("reciprocal conversation becomes one shared moment", conversation.Valid &&
            conversation.EffectiveInteractions?.Count == 2 && conversation.EffectiveResponses?.Count == 2 &&
            conversation.EffectiveAttention?[a].Target == b && conversation.EffectiveAttention?[b].Target == a &&
            IsContinuous(conversation, 2) && conversation.Text.Contains("engaged in one conversation", StringComparison.Ordinal) &&
            !conversation.Text.Contains("looking at the viewer", StringComparison.Ordinal) &&
            conversation.Document == reciprocal.Serialize());
        reciprocal.Characters[b].Locks.Add("attributes.gaze");
        var locked = composer.Build(reciprocal);
        Check("locked gaze leaves only the incompatible response dormant", locked.Valid && locked.EffectiveInteractions?.Count == 2 &&
            locked.EffectiveResponses?.ContainsKey("out") == false && locked.EffectiveAttention?.ContainsKey(b) == false &&
            locked.Issues.Any(issue => issue.Scope == "interaction/out/response" && issue.Kind == SceneIssueKind.Inactive) &&
            locked.Document == reciprocal.Serialize());
        reciprocal.Characters[b].Locks.Clear();
        Put(reciprocal.Characters[b].Attributes, "expression", "asleep");
        var eyesClosed = composer.Build(reciprocal);
        Check("closed-eye expression keeps the incompatible response dormant", eyesClosed.EffectiveResponses?.ContainsKey("out") == false &&
            eyesClosed.EffectiveAttention?.ContainsKey(b) == false && IsContinuous(eyesClosed, 2));

        var one = reciprocal.Clone();
        composer.Activate(one, [a]);
        var single = composer.Build(one);
        Check("single frame retains dormant relationships", IsContinuous(single, 1) && single.EffectiveInteractions?.Count == 0 &&
            single.Document == one.Serialize());

        foreach (var background in new[] { "transparent", "white", "tint" })
        {
            var plain = draft.Clone();
            Put(plain.Scene.Attributes, "background", background);
            Put(plain.Scene.Attributes, "focus", "scenery");
            Put(plain.Scene.Attributes, "camera", "dutch");
            Put(plain.Scene.Attributes, "composition", "wallpaper-right");
            Put(plain.Scene.Attributes, "style", "tvanime");
            Put(plain.Scene.Attributes, "sceneLighting", "exp2-light-golden");
            plain.Characters[a].References = JsonSerializer.SerializeToElement(new[] { "stored-reference.png" });
            var occupied = composer.Build(plain);
            Check($"{background} scopes visual treatment to the subjects", occupied.Valid && Line(occupied, "Focus") == "" &&
                Line(occupied, "Style") != "" && Line(occupied, "Lighting") != "" &&
                Line(occupied, "Background").Contains("free of scenery", StringComparison.Ordinal));
            composer.Activate(plain, []);
            var empty = composer.Build(plain);
            Check($"{background} remains genuinely empty", IsContinuous(empty, 0) && empty.References.Count == 0 &&
                new[] { "Camera", "Composition", "Focus", "Style", "Palette", "Lighting" }.All(field => Line(empty, field) == "") &&
                empty.Document == plain.Serialize() && Line(empty, "Background").Contains("uniform and empty", StringComparison.Ordinal));
        }

        var activity = draft.Clone();
        var actorA = activity.Characters[a];
        actorA.Action = new() { ActionId = "walk" };
        Check("walk uses an activity-compatible standing pose", composer.Build(activity).Text.Contains("natural step", StringComparison.Ordinal));
        actorA.Pose = new("ed-stool");
        Check("walk preserves an incompatible seated pose", composer.Build(activity).EffectiveActions?.ContainsKey(a) == false &&
            actorA.Action.ActionId == "walk");
        actorA.Action = new() { ActionId = "read", Action2Id = "turn-page" };
        var reading = composer.Build(activity);
        Check("seated reading carries a book and an applicable complement", reading.EffectiveAttention?[a].Kind == "book" &&
            (reading.Text.Contains("Supports an open book with one hand. Turns a page with the other.", StringComparison.Ordinal) ||
             reading.Text.Contains("open book in her own hands. Turns a page.", StringComparison.Ordinal)));
        actorA.Pose = new("selfie");
        Check("a pose with occupied hands keeps the configured action dormant", composer.Build(activity).EffectiveActions?.ContainsKey(a) == false &&
            actorA.Action.Action2Id == "turn-page");

        if (replayPlan is not null) Replay(composer, replayPlan, output, Check);
        Console.WriteLine($"Scene 2.5.2 focused checks: {passed} passed.");
    }

    static InteractionDraft Talk(string id, string source, string target) => new()
    {
        Id = id, SourceId = source, TargetId = target, TypeId = "talk-to", Response = new() { TypeId = "look-toward-source" }
    };

    static void Put(Dictionary<string, JsonElement> values, string key, string value) =>
        values[key] = JsonSerializer.SerializeToElement(value);

    static string Line(SceneComposition result, string name) => result.Text.Split('\n')
        .FirstOrDefault(line => line.StartsWith(name + ": ", StringComparison.Ordinal)) ?? "";

    static bool IsContinuous(SceneComposition result, int count) => result.Valid &&
        Line(result, "Frame").Contains("one continuous", StringComparison.Ordinal) &&
        Line(result, "Frame").Contains("Preserve reflections", StringComparison.Ordinal) &&
        result.Text.Split("\n\n").Count(block => block.StartsWith("Participant ", StringComparison.Ordinal)) == count;

    static void Replay(SceneComposer composer, string plan, string? output, Action<string, bool> check)
    {
        var bytes = File.ReadAllBytes(plan);
        using var frozen = JsonDocument.Parse(bytes);
        var cases = frozen.RootElement.EnumerateArray().Select(row =>
        {
            var raw = row.GetProperty("draft");
            var result = composer.Build(SceneDraft.Parse(raw.GetRawText()));
            var request = row.GetProperty("request");
            return new
            {
                id = row.GetProperty("id").GetString()!,
                group = row.GetProperty("group").Clone(),
                pair = row.TryGetProperty("pair", out var pair) ? pair.GetString() : null,
                changedAxis = row.TryGetProperty("changedAxis", out var axis) ? axis.GetString() : null,
                raw = raw.Clone(),
                result,
                recorded = new
                {
                    model = request.GetProperty("model").GetString(), quality = request.GetProperty("quality").GetString(),
                    size = request.GetProperty("size").GetString(), promptSha256 = Hash(request.GetProperty("prompt").GetString()!)
                },
                promptSha256 = Hash(result.Text)
            };
        }).ToDictionary(row => row.id, StringComparer.Ordinal);

        bool Contains(string id, string text) => cases[id].result.Text.Contains(text, StringComparison.Ordinal);
        check("all archived drafts replayed as valid compositions", cases.Count == 50 && cases.Values.All(row => row.result.Valid));
        check("C01 reads the visible book", Contains("C01", "open book in her own hands") && Contains("C01", "Turns a page"));
        check("C02 handles a visible portable camera", Contains("C02", "clearly visible handheld camera") && Contains("C02", "Adjusts the controls"));
        check("C07 retains flat tint without contradictory scene detail", IsContinuous(cases["C07"].result, 0) &&
            Contains("C07", "very light tint of teal") && !Contains("C07", "Focus: ") && !Contains("C07", "Dutch angle"));
        check("C10 emits one shared conversation and coherent gaze", IsContinuous(cases["C10"].result, 2) &&
            Contains("C10", "engaged in one conversation") && !Contains("C10", "looking at the viewer") &&
            cases["C10"].result.EffectiveResponses?.Count == 2);

        var pairs = cases.Values.Where(row => row.id.StartsWith('A')).GroupBy(row => row.pair).ToArray();
        check("all eight historical control pairs still isolate morphology at prompt level", pairs.Length == 8 && pairs.All(pair =>
        {
            var rows = pair.ToArray();
            return rows.Length == 2 && rows[0].changedAxis is { } axis && rows[1].changedAxis == axis &&
                IsSingleAxisPair(rows[0].raw, rows[1].raw, axis) && rows[0].result.Text != rows[1].result.Text &&
                WithoutMorphology(rows[0].result.Text) == WithoutMorphology(rows[1].result.Text);
        }));

        var coverage = Coverage(composer, cases.Values.Select(row => (row.id, row.result)));
        if (output is null) return;
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "replay-251-offline.json"), JsonSerializer.Serialize(new
        {
            mode = "offline-replay", providerRequests = 0, costUsd = 0,
            sourceSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)), composer.CatalogRef,
            coverage, cases = cases.Values
        }, SceneDraft.Json));
    }

    static bool IsSingleAxisPair(JsonElement left, JsonElement right, string axis)
    {
        var first = SceneDraft.Parse(left.GetRawText());
        var second = SceneDraft.Parse(right.GetRawText());
        if (first.ActiveCharacterIds.Count != 1 || !first.ActiveCharacterIds.SequenceEqual(second.ActiveCharacterIds)) return false;
        var id = first.ActiveCharacterIds[0];
        if (!first.Characters[id].Attributes.Remove(axis) || !second.Characters[id].Attributes.Remove(axis)) return false;
        return first.Serialize() == second.Serialize();
    }

    static object Coverage(SceneComposer composer, IEnumerable<(string Id, SceneComposition Result)> cases)
    {
        var fields = new Dictionary<string, string>
        {
            ["format"] = "Format", ["composition"] = "Composition", ["background"] = "Background", ["camera"] = "Camera",
            ["focus"] = "Focus", ["style"] = "Style", ["palette"] = "Palette", ["sceneLighting"] = "Lighting"
        };
        var universe = fields.Keys.SelectMany(field => composer.Selections.Engine.Catalog.Vars[field].Options.Select(option => field + "/" + option.Id))
            .Concat(composer.Catalog.Actions.Select(option => "action/" + option.Id))
            .Concat(composer.Catalog.InteractionTypes.Select(option => "interaction/" + option.Id))
            .Concat(composer.Catalog.ResponseTypes.Select(option => "response/" + option.Id)).ToHashSet(StringComparer.Ordinal);
        var candidates = cases.ToDictionary(row => row.Id, row =>
        {
            var scene = composer.Selections.ForScene(SceneDraft.Parse(row.Result.Document));
            return fields.Where(field => Line(row.Result, field.Value) != "" && scene.Values.ContainsKey(field.Key))
                .Select(field => field.Key + "/" + scene.Values[field.Key])
                .Concat(row.Result.EffectiveActions!.Values.Select(value => "action/" + value))
                .Concat(row.Result.EffectiveInteractions!.Values.Select(value => "interaction/" + value))
                .Concat(row.Result.EffectiveResponses!.Values.Select(value => "response/" + value))
                .Where(universe.Contains).ToHashSet(StringComparer.Ordinal);
        }, StringComparer.Ordinal);
        var eligible = candidates.Values.SelectMany(values => values).ToHashSet(StringComparer.Ordinal);
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var selected = new List<object>();
        const int budget = 10;
        for (var i = 0; i < budget; i++)
        {
            var next = candidates.Select(row => (id: row.Key, added: row.Value.Except(covered).Order(StringComparer.Ordinal).ToArray()))
                .OrderByDescending(row => row.added.Length).ThenBy(row => row.id, StringComparer.Ordinal).FirstOrDefault();
            if (next.added is not { Length: > 0 }) break;
            covered.UnionWith(next.added);
            selected.Add(new { next.id, next.added, cumulative = covered.Count });
            candidates.Remove(next.id);
        }
        return new { scope = "emitted scene options and effective activities in archived candidates", budget,
            totalCatalogOptions = universe.Count, eligibleOptions = eligible.Count, coveredOptions = covered.Count, selected };
    }

    static string WithoutMorphology(string text) => string.Join('\n', text.Split('\n')
        .Where(line => !line.StartsWith("Body morphology: ", StringComparison.Ordinal)));

    static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
