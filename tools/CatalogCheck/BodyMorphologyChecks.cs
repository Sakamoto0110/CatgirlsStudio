using System.Text.Json;
using System.Text.RegularExpressions;
using CatgirlsStudio.Core;

internal static class BodyMorphologyChecks
{
    const string Prefix = "Body morphology: ";

    public static void Run(PromptEngine engine, SceneComposer composer, List<string> problems, string? output)
    {
        var fields = BodyMorphology.Fields.Select(key => engine.Catalog.Vars[key]).ToArray();
        var newFields = fields.Where(field => field.SceneOnly).ToArray();
        var report = new List<object>();
        var passed = new List<string>();
        void Check(string name, bool success)
        {
            if (success) passed.Add(name);
            else problems.Add("body morphology: " + name);
        }
        Check("11 axes, eight single-choice additions and an empty default", fields.Length == 11 && newFields.Length == 8 &&
            fields.All(field => field.Identity && !field.Multi && field.Default == BodyMorphology.Unspecified &&
                field.Find(field.Default)?.En == "" && field.Options.Select(option => option.Id).Distinct().Count() == field.Options.Count &&
                composer.Catalog.FieldScopes.GetValueOrDefault(field.Key) == "character") &&
            newFields.All(field => field.Group == BodyMorphology.Group && field.Options.Count == (field.Key == "muscleDefinition" ? 5 : 4)));
        Check("legacy defaults do not materialize scene-only fields", newFields.All(field =>
            !engine.DefaultSelection().Values.ContainsKey(field.Key) && !engine.Catalog.IdentityVars.Contains(field)));

        var draft = composer.New();
        // All body fields must be observable in this independence matrix.
        draft.Scene.Attributes["camera"] = JsonSerializer.SerializeToElement("full");
        for (var count = 1; count <= 3; count++)
        {
            if (count > 1) composer.Selections.AddCharacter(draft);
            var ids = draft.ActiveCharacterIds.ToArray();
            var added = draft.Characters[ids[^1]];
            Check($"missing fields are neutral at {count} active", !Actor(composer.Build(draft), count).Contains(Prefix, StringComparison.Ordinal));
            var neutral = composer.Build(draft);
            foreach (var field in fields) Set(added, field.Key, BodyMorphology.Unspecified);
            Check($"explicit notset matches missing at {count} active", composer.Build(draft).Text == neutral.Text);
            foreach (var field in fields)
                Set(added, field.Key, field.Options[(count - 1) % (field.Options.Count - 1) + 1].Id);
            var baseline = composer.Build(draft);
            for (var ordinal = 1; ordinal <= count; ordinal++)
            foreach (var field in fields)
            foreach (var option in field.Options)
            {
                var selected = draft.Clone();
                var actor = selected.Characters[ids[ordinal - 1]];
                var previousId = actor.Attributes[field.Key].GetString();
                Set(actor, field.Key, option.Id);
                var actual = composer.Build(selected);
                var earlier = Actor(baseline, ordinal);
                var changed = Actor(actual, ordinal);
                var expectedLine = Expected(fields, actor);
                var sameOtherParts = WithoutMorphology(baseline.Text, ordinal) == WithoutMorphology(actual.Text, ordinal);
                var success = actual.Valid && expectedLine.Length > 0 && Morphology(changed) == expectedLine && sameOtherParts &&
                    (Morphology(earlier) == Morphology(changed)) == (previousId == option.Id) &&
                    actual.Document == selected.Serialize();
                report.Add(new { count, ordinal, field = field.Key, option = option.Id, component = expectedLine, sameOtherParts, success });
                Check($"one-field edit {field.Key}/{option.Id} for participant {ordinal} of {count}", success);
            }
        }
        var fullySpecified = composer.Build(draft);
        composer.Activate(draft, []);
        Check("zero active characters emit no anatomy", !composer.Build(draft).Text.Contains(Prefix, StringComparison.Ordinal));

        var target = composer.New();
        target.Scene.Attributes["camera"] = JsonSerializer.SerializeToElement("full");
        var a = target.ActiveCharacterIds.Single();
        _ = composer.Selections.AddCharacter(target);
        var b = target.ActiveCharacterIds[1];
        Set(target.Characters[a], "hipWidth", "wide");
        Set(target.Characters[a], "bustSize", "small");
        Set(target.Characters[a], "thighThickness", "thick");
        Set(target.Characters[b], "hipWidth", "narrow");
        Set(target.Characters[b], "bustSize", "large");
        Set(target.Characters[b], "gluteSize", "large");
        target.Characters[b].Locks.Add("attributes.bustSize");
        var source = Actor(composer.Build(target), 1);
        var copied = composer.Selections.CopyAppearance(target, a, b, ["hipWidth", "bustSize", "gluteSize"]);
        var afterCopy = composer.Build(target);
        Check("selective copy honors the destination lock and copies unspecified as a reset",
            copied.SequenceEqual(["hipWidth", "gluteSize"]) && Actor(afterCopy, 1) == source &&
            Morphology(Actor(afterCopy, 2)).Contains("Large bust volume. Wide hip span.", StringComparison.Ordinal) &&
            !Morphology(Actor(afterCopy, 2)).Contains("gluteal", StringComparison.OrdinalIgnoreCase) &&
            !Morphology(Actor(afterCopy, 2)).Contains("thigh", StringComparison.OrdinalIgnoreCase));

        var preset = target.Clone();
        var beforePreset = Morphology(Actor(composer.Build(preset), 1));
        composer.Selections.ApplyPreset(preset, a, "exp2-pf-shore-classic");
        Check("character pose and outfit preset preserve morphology", preset.Characters[a].Pose?.PrefabId == "exp2-pf-shore-classic" &&
            Morphology(Actor(composer.Build(preset), 1)) == beforePreset);
        preset.Scene.Attributes["style"] = JsonSerializer.SerializeToElement("chibi");
        var chibi = composer.Build(preset);
        Check("chibi rendering keeps adult identity and authored proportions", chibi.Text.Contains("chibi-inspired anime rendering", StringComparison.Ordinal) &&
            Actor(chibi, 1).Contains("An adult", StringComparison.Ordinal) && Morphology(Actor(chibi, 1)) == beforePreset &&
            !chibi.Text.Contains("oversized head", StringComparison.OrdinalIgnoreCase) &&
            !chibi.Text.Contains("small rounded body", StringComparison.OrdinalIgnoreCase));
        Check("garment profile remains in the composed prompt", ((OutfitEngine)engine.Provider!).Text(OutfitEngine.ModestyVar,
            composer.Selections.ForCharacter(preset, a)) is { Length: > 0 } guard && Actor(chibi, 1).Contains(guard, StringComparison.Ordinal));

        var invalid = target.Clone();
        Set(invalid.Characters[a], "hipWidth", PromptEngine.Custom);
        Check("unknown or free-text local axis is diagnosed and preserved",
            !composer.Build(invalid).Valid && SceneDraft.Parse(composer.Build(invalid).Document).Characters[a]
                .Attributes["hipWidth"].GetString() == PromptEngine.Custom);
        invalid = target.Clone();
        invalid.Scene.Attributes["bustSize"] = JsonSerializer.SerializeToElement("small");
        Check("scene attributes cannot set another actor's morphology", !composer.Build(invalid).Valid);

        var previous = target.Clone();
        previous.CatalogRef = SceneCatalog.PreviousCatalogRef;
        previous.Scene.Extensions = new() { ["fixture"] = JsonSerializer.SerializeToElement("preserve") };
        foreach (var character in previous.Characters.Values)
            foreach (var field in newFields) character.Attributes.Remove(field.Key);
        var untouched = previous.Serialize();
        var rebased = composer.UpgradeDraft(previous);
        var roundtrip = SceneDraft.Parse(composer.Build(previous).Document);
        Check("2.5 draft upgrades only its catalog reference with no input mutation",
            previous.Serialize() == untouched && rebased.CatalogRef == composer.CatalogRef && roundtrip.Serialize() == rebased.Serialize() &&
            rebased.Serialize().Replace(composer.CatalogRef, SceneCatalog.PreviousCatalogRef, StringComparison.Ordinal) == untouched);
        var foreign = previous.Clone();
        foreign.CatalogRef = "sha256:unrecognized";
        Check("foreign catalog references are rejected", !composer.Build(foreign).Valid);
        Check("asymmetric participants round-trip with their own morphology",
            SceneDraft.Parse(fullySpecified.Document).Serialize() == fullySpecified.Document &&
            Morphology(Actor(fullySpecified, 1)) != Morphology(Actor(fullySpecified, 2)));

        var legacy = engine.DefaultSelection();
        legacy.Values["camera"] = "full";
        legacy.Values["height"] = "tall";
        using var json = JsonDocument.Parse(legacy.ToJson().ToJsonString());
        var migrated = composer.Selections.FromLegacy(json.RootElement, composer.CatalogRef);
        var legacyActor = migrated.Characters[migrated.ActiveCharacterIds.Single()];
        Check("2.0 legacy selection keeps its exact prompt", composer.Build(migrated).Text == engine.Build(legacy).Text);
        Set(legacyActor, "legProportion", "short");
        var adopted = composer.Build(migrated);
        Check("local morphology opts a legacy import into scoped composition", adopted.Text.Contains("Tall adult stature.", StringComparison.Ordinal) &&
            adopted.Text.Contains("Relatively short legs compared with the torso.", StringComparison.Ordinal) &&
            !adopted.Text.Contains("long limbs", StringComparison.Ordinal) && migrated.Legacy?.Compatibility == true);
        Set(legacyActor, "legProportion", BodyMorphology.Unspecified);
        Check("clearing local morphology restores legacy prompt compatibility", composer.Build(migrated).Text == engine.Build(legacy).Text);

        var wardrobe = AuditWardrobe(engine, fields, problems);
        Console.WriteLine($"Body morphology: {report.Count} individual mutations, {passed.Count - report.Count} additional checks passed.");
        Console.WriteLine($"Wardrobe audit: {wardrobe.Pieces} pieces, {wardrobe.Properties} property options, {wardrobe.Profiles} coverage profiles.");
        if (output is not null)
        {
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, "body-morphology.json"),
                JsonSerializer.Serialize(new
                {
                    composer.CatalogRef, mutations = report, checks = passed,
                    wardrobe = new { wardrobe.Pieces, wardrobe.Properties, wardrobe.Profiles }
                }, SceneDraft.Json));
        }
    }

    static (int Pieces, int Properties, int Profiles) AuditWardrobe(PromptEngine engine, VarDef[] fields, List<string> problems)
    {
        var outfit = (OutfitEngine)engine.Provider!;
        var mutated = engine.DefaultSelection();
        foreach (var field in fields) mutated.Values[field.Key] = field.Options[^1].Id;
        var unset = engine.DefaultSelection();
        var pattern = new Regex(@"\b(?:hourglass|body type|curvaceous|long limbs|short limbs|wide hips|narrow hips|large breasts|small breasts|slim thighs|thick thighs|long legs|short legs|broad shoulders|narrow shoulders|round cheeks)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var tokens = fields.SelectMany(field => new[] { "{{" + field.Key + "}}", "{" + field.Key + "}", "{{" + field.Key + "." }).ToArray();
        void Audit(string id, string text)
        {
            if (pattern.IsMatch(text) || tokens.Any(token => text.Contains(token, StringComparison.Ordinal)))
                problems.Add($"body morphology: wardrobe {id} contains an anatomy instruction");
        }
        var pieces = outfit.Slots.Values.SelectMany(slot => slot.Pieces).ToArray();
        foreach (var piece in pieces)
        {
            var id = $"{piece.Slot}/{piece.Id}";
            Audit(id, piece.En);
            if (outfit.PieceText(piece.Slot, piece, unset) != outfit.PieceText(piece.Slot, piece, mutated))
                problems.Add($"body morphology: wardrobe {id} changed when only anatomy changed");
        }
        foreach (var prop in outfit.Props.Values)
            foreach (var option in prop.Options) Audit(prop.Key + "/" + option.Id, option.En);
        foreach (var (id, text) in outfit.Modesty) Audit("profile/" + id, text);
        return (pieces.Length, outfit.Props.Values.Sum(prop => prop.Options.Count), outfit.Modesty.Count);
    }

    static string Expected(IEnumerable<VarDef> fields, CharacterDraft actor)
    {
        var descriptions = fields.Select(field => field.Find(actor.Attributes[field.Key].GetString())!)
            .Select(option => option.Field("sceneText") ?? option.En).Where(text => text.Length > 0);
        return Prefix + string.Join(" ", descriptions) +
            " Apply these independent proportions to this adult character. Fit clothing to them." +
            " Prefer the selected proportions over any shape implied by clothing, pose, or rendering style.";
    }

    static string WithoutMorphology(string prompt, int ordinal) =>
        prompt.Replace(Actor(prompt, ordinal), string.Join('\n', Actor(prompt, ordinal).Split('\n')
            .Where(line => !line.StartsWith(Prefix, StringComparison.Ordinal))), StringComparison.Ordinal);

    static string Actor(SceneComposition result, int ordinal) => Actor(result.Text, ordinal);
    static string Actor(string prompt, int ordinal) => prompt.Split("\n\n").FirstOrDefault(block =>
        block.StartsWith($"Participant {ordinal}\n", StringComparison.Ordinal)) ?? "";
    static string Morphology(string actor) => actor.Split('\n').FirstOrDefault(line => line.StartsWith(Prefix, StringComparison.Ordinal)) ?? "";
    static void Set(CharacterDraft actor, string field, string option) => actor.Attributes[field] = JsonSerializer.SerializeToElement(option);
}
