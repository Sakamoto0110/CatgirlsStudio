using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CatgirlsStudio.Core;

internal static class ContextCoverageChecks
{
    static readonly string[] Fields =
        ["background", "format", "composition", "camera", "focus", "palette", "style", "sceneLighting", "coastalWeather", "beachProps", "sceneAccentColor"];

    static readonly Dictionary<string, string> SceneComponents = new(StringComparer.Ordinal)
    {
        ["background"] = "Background", ["format"] = "Format", ["composition"] = "Composition", ["camera"] = "Camera", ["focus"] = "Focus",
        ["palette"] = "Palette", ["style"] = "Style", ["sceneLighting"] = "Lighting",
        ["coastalWeather"] = "Coastal conditions", ["beachProps"] = "Scene prop"
    };

    static readonly Dictionary<string, string[]> AuthoredLandmarks = new(StringComparer.Ordinal)
    {
        ["transparent"] = ["background (PNG)", "no floor shadow"], ["white"] = ["solid white", "without texture or shadow"],
        ["tint"] = ["plain soft backdrop", "light tint"],
        ["bedroom"] = ["fairy lights and plush pillows"], ["livingroom"] = ["soft sofa", "knitted throw", "lamp"],
        ["kitchen"] = ["potted herbs", "kettle", "natural sunlight"], ["studydesk"] = ["desk lamp", "stack of books", "mug", "night exterior"],
        ["cafe"] = ["rainy window", "warm indoor lamplight"], ["library"] = ["tall wooden bookshelves"],
        ["bookstore"] = ["crowded wooden shelves", "hanging lamps"], ["aquarium"] = ["fish drifting overhead", "soft blue light"],
        ["train"] = ["countryside passing by", "sunlight through the windows"], ["konbini"] = ["tidy shelves", "glowing sign outside"],
        ["snow"] = ["gently falling snow", "warm shop lights"], ["rooftop"] = ["distant city skyline", "sunset light"],
        ["festival"] = ["paper lanterns and food stalls", "dusk"], ["christmas"] = ["small wooden stalls", "twinkling festive lights"],
        ["forest"] = ["green forest", "sunbeams filtering through the leaves"], ["beach"] = ["open shoreline", "sunset light", "gentle waves", "soft pink clouds"],
        ["starryhill"] = ["grassy hill", "star-filled sky"], ["classroom"] = ["tall windows and rows of wooden desks", "warm afternoon sunlight"],
        ["hallway"] = ["shoe lockers", "bright ambient daylight"], ["studio-noir"] = ["charcoal seamless backdrop", "narrow softbox glow"],
        ["studio-velvet"] = ["deep burgundy velvet curtains", "diffused warm light"], ["studio-arch"] = ["tall plaster arch", "warm indirect light"],
        ["studio-amber"] = ["amber glass panels", "gentle rim light"], ["studio-rose"] = ["dusty rose fabric panels", "softly graduated shadows"],
        ["studio-cobalt"] = ["cobalt-blue photographic backdrop", "soft luminous edge"],
        ["studio-spot"] = ["theater stage", "single soft spotlight", "faint golden dust"], ["studio-perfume"] = ["sculptural glass bottles", "soft reflections"],
        ["studio-marble"] = ["pale marble", "brass accents", "indirect light"], ["studio-shadow"] = ["neutral studio wall", "geometric window shadows"],
        ["studio-bokeh"] = ["muted dark backdrop", "softly glowing light points", "warm light points"],
        ["evening-lounge"] = ["deep green velvet seating", "shaded lamps"], ["candle-dinner"] = ["restaurant table", "flowers and candles", "soft candlelight"],
        ["jazz-lobby"] = ["art deco jazz venue", "bare stage", "copper lamps"], ["hotel-atrium"] = ["tall arches", "golden light", "pendant lamps"],
        ["city-window-night"] = ["floor-to-ceiling window", "distant city lights at night"],
        ["city-neon-rain"] = ["rain-slicked city street", "muted pink and blue neon lights"],
        ["terrace-candles"] = ["rooftop terrace", "small lanterns", "softly lit skyline"],
        ["moon-balcony"] = ["stone balcony", "soft breeze", "moonlight on the sea"], ["moon-garden"] = ["flowering shrubs", "pale moonlight"],
        ["night-conservatory"] = ["tiny lamps among dark green foliage", "warm lamplight at night"],
        ["rain-arcade"] = ["reflections on polished stone", "nighttime ambient light"], ["grand-stair"] = ["sculpted balustrade", "soft daylight"],
        ["gallery-evening"] = ["minimalist sculptures", "warm indirect light"], ["museum-arch"] = ["pale stone arches", "gentle afternoon shadows"],
        ["rose-garden"] = ["white stone path", "soft golden-hour light"], ["golden-vineyard"] = ["long rows of vines", "golden evening light"],
        ["silk-window"] = ["sheer curtains", "warm wooden floor", "sunlight"], ["lake-dusk"] = ["lakeside terrace", "purple twilight"],
        ["desert-gold"] = ["rolling desert dunes", "clear horizon", "golden-hour light"],
        ["tropical-veranda"] = ["green palms", "late-afternoon light"], ["evening-harbor"] = ["harbor promenade", "blue-hour light", "warm reflections"],
        ["exp2-beach-pier"] = ["wooden pier", "distant shoreline", "calm coastal water"]
    };

    internal sealed record OptionCase(string Field, string Id, int Active, string Context, string Original,
        string Outcome, string[] AddedPromptLines, string[] Diagnostics);

    public static void Run(PromptEngine engine, SceneComposer composer, List<string> problems, string? report)
    {
        var rows = new List<OptionCase>();
        var legacy = new StringBuilder();

        // A control uses an intentionally empty input for just the tested field. The selected
        // option only counts as emitted when it changes the composed Scene block.
        foreach (var field in Fields)
        {
            var options = field == "sceneAccentColor" ? engine.Catalog.Lists["colors"] : engine.Catalog.Vars[field].Options;
            var multi = engine.Catalog.Vars.GetValueOrDefault(field)?.Multi == true;
            foreach (var option in options)
            foreach (var count in new[] { 0, 1, 2, 3 })
            {
                var draft = Draft(composer, count);
                var context = field == "sceneAccentColor" ? "tint" :
                    option.Id is "exp2-pool-eye-level" or "exp2-light-pool-reflect" ? "exp2-pool-infinity" : "exp2-beach-white";
                Set(draft, "background", context);
                Set(draft, "format", "square");
                Set(draft, "focus", "scenery");
                Set(draft, "camera", field == "composition" && count > 0 ? "full" : "dutch");
                if (count > 0 && field is "camera" or "composition" or "focus")
                    draft.Scene.Targets[field] = new("character", draft.ActiveCharacterIds[^1]);
                if (count > 0 && option.Id == "exp2-seated-editorial")
                    draft.Characters[draft.ActiveCharacterIds[^1]].Pose = new("ed-stool");
                if (multi) draft.Scene.Attributes[field] = JsonSerializer.SerializeToElement(new[] { option.Id });
                else Set(draft, field, option.Id);

                var made = composer.Build(draft);
                if (multi) draft.Scene.Attributes[field] = JsonSerializer.SerializeToElement(Array.Empty<string>());
                else if (field == "sceneAccentColor") draft.Scene.Attributes.Remove(field);
                else Set(draft, field, PromptEngine.Custom);
                var control = composer.Build(draft);
                var actual = SceneLines(made);
                var added = RelevantLines(field, actual).Except(RelevantLines(field, SceneLines(control)), StringComparer.Ordinal).ToArray();
                var notes = made.Issues.Where(i => i.Scope == field && i.Kind != SceneIssueKind.Unknown).Select(i => i.Detail).ToArray();
                var outcome = added.Length > 0 ? "emitted" : option.En.Length == 0 && made.SceneFields.Contains(field)
                    ? "neutral" : notes.Length > 0 ? "diagnosed" : "missing";
                rows.Add(new(field, option.Id, count, field == "background" ? option.Id : context, option.En, outcome, added, notes));
                Verify(option, field, count, actual, outcome, made, problems);
                var allowed = field switch
                {
                    "background" when option.Id is "transparent" or "white" or "tint" && count == 0 =>
                        new[] { "Background", "Lighting", "Coastal conditions", "Focus", "Camera", "Style", "Palette" },
                    "background" when option.Id is "transparent" or "white" or "tint" =>
                        new[] { "Background", "Lighting", "Coastal conditions", "Focus" },
                    "background" => new[] { "Background", "Lighting", "Coastal conditions" },
                    "sceneAccentColor" => ["Background", "Palette"],
                    "camera" when count > 0 && option.Id is "closeabove" or "portrait" or "waist" or "knees" =>
                        ["Camera", $"Participant {count}/Appearance"],
                    _ => new[] { SceneComponents[field] }
                };
                VerifyChangedComponents($"scene {field}/{option.Id} at {count} active", control, made, allowed, problems);
            }
        }

        VerifyDependencies(engine, composer, problems);
        VerifyTargets(composer, problems);
        var independence = SceneIndependenceChecks.Run(engine, composer, problems);
        foreach (var prefab in engine.Catalog.Prefabs)
        foreach (var species in new[] { "catgirl", "human" })
        {
            var selection = engine.DefaultSelection(prefab.Id);
            foreach (var (field, value) in prefab.Defaults) engine.ApplyDefault(field, value, selection);
            selection.Values["species"] = species;
            using var input = JsonDocument.Parse(selection.ToJson().ToJsonString());
            var migrated = composer.Selections.FromLegacy(input.RootElement, composer.CatalogRef);
            var prompt = composer.Build(migrated).Text;
            if (prompt != engine.Build(selection).Text) problems.Add($"context: legacy {prefab.Id}/{species} changed");
            legacy.Append(prefab.Id).Append('/').Append(species).Append('\n').Append(prompt).Append('\n');
        }

        var summary = rows.GroupBy(row => (row.Field, row.Active))
            .Select(group => new
            {
                group.Key.Field, group.Key.Active, total = group.Count(),
                emitted = group.Count(row => row.Outcome == "emitted"),
                neutral = group.Count(row => row.Outcome == "neutral"),
                diagnosed = group.Count(row => row.Outcome == "diagnosed"),
                missing = group.Count(row => row.Outcome == "missing")
            }).ToList();
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(legacy.ToString())));
        Console.WriteLine($"Context matrix: {rows.Count} prompts, {rows.Count(r => r.Outcome == "emitted")} emitted. Legacy SHA-256: {digest}");
        if (report is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report))!);
            File.WriteAllText(report, JsonSerializer.Serialize(
                new { legacyPrompts = engine.Catalog.Prefabs.Count * 2, legacySha256 = digest, summary, cases = rows, independence }, SceneDraft.Json));
        }
    }

    static void Set(SceneDraft draft, string field, string id) => draft.Scene.Attributes[field] = JsonSerializer.SerializeToElement(id);

    static string[] SceneLines(SceneComposition result) =>
        result.Text.Split("\n\n", 2)[0].Split('\n').Skip(1).Where(line => line.Length > 0).ToArray();

    static IEnumerable<string> RelevantLines(string field, IEnumerable<string> lines) => field == "sceneAccentColor"
        ? lines.Where(line => line.StartsWith("Background: ", StringComparison.Ordinal) || line.StartsWith("Palette: ", StringComparison.Ordinal))
        : lines.Where(line => line.StartsWith(SceneComponents[field] + ": ", StringComparison.Ordinal));

    internal static string[] VerifyChangedComponents(string name, SceneComposition before, SceneComposition after,
        string[] allowed, List<string> problems, string? required = null)
    {
        static Dictionary<string, string> Components(string text)
        {
            var entries = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var block in text.Split("\n\n"))
            {
                var lines = block.Split('\n');
                if (lines[0] == "Scene")
                {
                    foreach (var group in lines.Skip(1).GroupBy(line => line.Split(':', 2)[0]))
                        entries.Add(group.Key, string.Join('\n', group));
                }
                else if (lines.Length > 1 && lines[0].StartsWith("Participant ", StringComparison.Ordinal))
                {
                    for (var i = 1; i < lines.Length; i++)
                    {
                        var category = i == 1 ? "Appearance" : lines[i].Split(':', 2)[0];
                        entries.Add(lines[0] + "/" + category, lines[i]);
                    }
                }
                else
                {
                    entries.Add(lines[0].StartsWith("Action: ", StringComparison.Ordinal) ? "Action" :
                        lines[0] == "Interactions in the same moment" ? lines[0] : "Closing", block);
                }
            }
            return entries;
        }

        var oldParts = Components(before.Text);
        var newParts = Components(after.Text);
        var changed = oldParts.Keys.Union(newParts.Keys).Where(key => oldParts.GetValueOrDefault(key) != newParts.GetValueOrDefault(key)).ToArray();
        if (changed.Except(allowed).Any() || required is not null && !changed.Contains(required, StringComparer.Ordinal))
            problems.Add($"independence: {name}: expected changes within [{string.Join(", ", allowed)}], changed [{string.Join(", ", changed)}]");
        return changed;
    }

    static SceneDraft Draft(SceneComposer composer, int count)
    {
        var draft = composer.New();
        while (draft.ActiveCharacterIds.Count < count) composer.Selections.AddCharacter(draft);
        if (count == 0) composer.Activate(draft, []);
        return draft;
    }

    static void Verify(OptionDef option, string field, int count, string[] lines, string outcome,
        SceneComposition made, List<string> problems)
    {
        var needsPeople = field switch
        {
            "camera" => option.Id is not ("high" or "dutch" or "exp2-pool-eye-level"),
            "composition" => option.Id == "mascot",
            "focus" => option.Id is "face" or "outfit",
            _ => false
        };
        var expected = option.En.Length == 0 ? "neutral" : count == 0 && needsPeople ? "diagnosed" : "emitted";
        var scope = $"context: {field}/{option.Id} at {count} active";
        if (outcome != expected || !made.Valid)
            problems.Add($"{scope}: expected {expected}, received {outcome}");
        var scene = string.Join('\n', lines);
        if (scene.Contains("{{", StringComparison.Ordinal) || scene.Contains(", .", StringComparison.Ordinal))
            problems.Add($"{scope}: unresolved context or punctuation");
        if (count == 0 && Regex.IsMatch(scene, @"\b(she|her|the character|participants?|faces?|anatomy|head-and-shoulders)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            problems.Add($"{scope}: participant-specific text in an empty scene");
        if (field != "background") return;
        var literals = AuthoredLandmarks.TryGetValue(option.Id, out var landmarks) ? landmarks :
            Regex.Split(option.En, @"\{\{[^}]+\}\}").Select(part => part.Trim(' ', ',', '.'));
        foreach (var literal in literals)
            if (literal.Length != 0 && !scene.Contains(literal, StringComparison.Ordinal))
                problems.Add($"{scope}: omitted original description '{literal}'");
    }

    static void VerifyDependencies(PromptEngine engine, SceneComposer composer, List<string> problems)
    {
        foreach (var background in engine.Catalog.Vars["background"].Options)
        foreach (var count in new[] { 0, 1, 2, 3 })
        {
            var draft = Draft(composer, count);
            Set(draft, "background", background.Id);
            Set(draft, "coastalWeather", "exp2-weather-breeze");
            draft.Scene.Attributes["beachProps"] = JsonSerializer.SerializeToElement(
                new[] { "exp2-prop-parasol", "exp2-prop-towel" });
            Set(draft, "sceneLighting", "exp2-light-golden");
            var result = composer.Build(draft);
            var scene = string.Join('\n', SceneLines(result));
            var coastal = background.En.Contains("{{coastalWeather}}", StringComparison.Ordinal) || background.Id == "beach";
            var props = background.En.Contains("{{beachProps}}", StringComparison.Ordinal) || background.Id == "beach";
            var lit = count > 0 || background.Id is not ("transparent" or "white" or "tint");
            bool Retained(string field, string reason) => result.Issues.Any(issue =>
                issue.Scope == field && issue.Kind == SceneIssueKind.Inactive && issue.Detail.Contains(reason, StringComparison.Ordinal));
            if (!result.Valid ||
                (Count("a light sea breeze") == 1) != coastal ||
                (Count("a simple beach parasol standing nearby") == 1 && Count("a folded beach towel") == 1) != props ||
                (Count("low warm golden sunlight") == 1) != lit ||
                Retained("coastalWeather", "no coastal weather instructions") == coastal ||
                Retained("beachProps", "no beach prop instructions") == props ||
                Retained("sceneLighting", "nothing to light") == lit ||
                scene.Contains("moving the hair and loose outer fabric", StringComparison.Ordinal) ||
                result.Document != draft.Serialize())
                problems.Add($"context: {background.Id} at {count} active failed the dependency replay");
            int Count(string phrase) => Regex.Count(scene, Regex.Escape(phrase));
        }
        Console.WriteLine($"Context dependencies: {engine.Catalog.Vars["background"].Options.Count * 4} prompts.");
    }

    static void VerifyTargets(SceneComposer composer, List<string> problems)
    {
        var draft = Draft(composer, 3);
        var ids = draft.ActiveCharacterIds.ToArray();
        Set(draft, "background", "bedroom");
        Set(draft, "camera", "portrait");
        Set(draft, "focus", "balanced");
        Set(draft, "format", "wide");
        void Check(string name, Func<SceneComposition, bool> passes)
        {
            var result = composer.Build(draft);
            if (!result.Valid || !passes(result)) problems.Add($"context: {name}");
        }
        static bool Camera(SceneComposition result, string text) =>
            SceneLines(result).Any(line => line.StartsWith("Camera: ", StringComparison.Ordinal) &&
                line.Contains(text, StringComparison.Ordinal));
        static bool Inactive(SceneComposition result, string field, string reason) =>
            result.Issues.Any(issue => issue.Scope == field && issue.Kind == SceneIssueKind.Inactive &&
                issue.Detail.Contains(reason, StringComparison.Ordinal));

        Check("automatic N-person camera and focus", result => Camera(result, "of the participants.") &&
            result.Text.Contains("Give the faces primary emphasis", StringComparison.Ordinal));
        composer.Activate(draft, [ids[0]]);
        Check("automatic singular camera and focus", result => Camera(result, "of the participant.") &&
            result.Text.Contains("Give the face primary emphasis", StringComparison.Ordinal));
        composer.Activate(draft, ids);
        draft.Scene.Targets["camera"] = new("character", ids[1]);
        Check("explicit second participant", result => Camera(result, "of Participant 2."));
        draft.Interactions.Add(new() { Id = "target-pair", SourceId = ids[0], TargetId = ids[2], TypeId = "talk-to" });
        draft.Scene.Targets["camera"] = new("interaction", "target-pair");
        Check("effective interaction camera", result => Camera(result, "of Participant 1 and Participant 3."));
        composer.Activate(draft, [ids[1]]);
        Check("suspended interaction is not retargeted", result => !Camera(result, "") &&
            Inactive(result, "camera", "selected target is unavailable"));

        Set(draft, "camera", "high");
        draft.Scene.Targets["camera"] = new("scene");
        Check("explicit environment alongside a participant", result => Camera(result, "looking down over the setting") &&
            !Camera(result, "Participant"));
        composer.Activate(draft, []);
        Set(draft, "composition", "wallpaper-right");
        draft.Scene.Targets["composition"] = new("character", ids[0]);
        Check("suspended subject retains usable environment variant", result =>
            result.Text.Contains("21:9 ultrawide", StringComparison.Ordinal) &&
            Inactive(result, "composition", "uses its environment wording"));

        Set(draft, "camera", "exp2-pool-eye-level");
        Set(draft, "sceneLighting", "exp2-light-pool-reflect");
        Check("pool choices outside a pool are diagnosed", result => !Camera(result, "") &&
            Inactive(result, "camera", "requires a background with a swimming pool") &&
            Inactive(result, "sceneLighting", "requires a background with a swimming pool"));
        foreach (var id in new[] { "exp2-pool-infinity", "exp2-pool-villa", "exp2-pool-rooftop", "exp2-pool-mosaic" })
        {
            Set(draft, "background", id);
            Check(id + " emits both pool choices", result => Camera(result, "from beside the pool") &&
                SceneLines(result).Any(line => line.StartsWith("Lighting: soft reflected pool light", StringComparison.Ordinal)) &&
                !Inactive(result, "sceneLighting", "requires a background with a swimming pool"));
        }
        Set(draft, "camera", "dutch");
        Set(draft, "sceneLighting", "exp2-light-none");
        Set(draft, "background", "tint");
        Set(draft, "palette", "mono");
        const string hex = "#B12AB3";
        Set(draft, "sceneAccentColor", hex);
        var accent = ColorWords.Phrase(hex);
        Check("hex scene accent binds to tint and mono", result =>
            result.Text.Contains($"very light tint of {accent}", StringComparison.Ordinal) &&
            !result.Text.Contains("Palette: ", StringComparison.Ordinal) && Inactive(result, "palette", "no scenery to render"));
        Set(draft, "background", "bedroom");
        Set(draft, "palette", "pastel");
        Check("unused scene accent is retained and explained", result =>
            !result.Text.Contains(accent, StringComparison.Ordinal) &&
            Inactive(result, "sceneAccentColor", "do not use the scene accent"));
        Console.WriteLine("Context targets and pool guards: 14 checks.");
    }
}
