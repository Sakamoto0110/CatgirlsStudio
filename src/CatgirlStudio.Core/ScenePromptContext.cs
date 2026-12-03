using System.Text.Json;
using System.Text.RegularExpressions;

namespace CatgirlStudio.Core;

/// <summary>Adapts the canonical text for Studio's scene block. The legacy composer still reads the original options.</summary>
internal sealed partial class ScenePromptContext(PromptEngine engine, SceneDraft draft, Selection selection,
    IReadOnlyDictionary<string, string> labels, IReadOnlySet<string> catCharacters,
    IReadOnlyDictionary<string, SceneActorContext.Pose> actorContexts,
    IReadOnlySet<string> effectiveInteractions, HashSet<string> fields, List<SceneIssue> issues)
{
    sealed record Variant(string? Environment, string? WithPeople = null);
    static Variant Shared(string text) => new(text, text);

    // Options absent here use the canonical wording. A null environment variant means the
    // authored instruction needs people. A null participant variant reuses the canonical wording.
    static readonly Dictionary<string, Dictionary<string, Variant>> Variants = new(StringComparer.Ordinal)
    {
        ["format"] = new()
        {
            ["portrait"] = Shared("Create a vertical illustration, 1024x1536."),
            ["square"] = Shared("Create a square illustration, 1024x1024."),
            ["mascot"] = new(null,
                "Create a vertical illustration, 1024x1536, as a desktop mascot composition. Keep {{subjects}} visible from head to toe for use on a desktop wallpaper."),
            ["landscape"] = new(
                "Create a horizontal illustration, 1536x1024, as a desktop wallpaper. Keep visual interest in the right third and the left two-thirds calm, with room for desktop icons.",
                "Create a horizontal illustration, 1536x1024, as a desktop wallpaper. Place {{subjects}} in the right third and keep the left two-thirds calm and mostly empty, with room for desktop icons."),
            ["wide"] = new(
                "Create a horizontal illustration, 2560x1080 (21:9 ultrawide), as a desktop wallpaper. Keep visual interest in the right third and the left two-thirds calm, with room for desktop icons.",
                "Create a horizontal illustration, 2560x1080 (21:9 ultrawide), as a desktop wallpaper. Place {{subjects}} in the right third and keep the left two-thirds calm and mostly empty, with room for desktop icons."),
            ["fhd"] = new(
                "Create a horizontal illustration, 1920x1080 (16:9), as a desktop wallpaper. Keep visual interest in the right third and the left two-thirds calm, with room for desktop icons.",
                "Create a horizontal illustration, 1920x1080 (16:9), as a desktop wallpaper. Place {{subjects}} in the right third and keep the left two-thirds calm and mostly empty, with room for desktop icons."),
            ["vertical"] = new(
                "Create a vertical illustration, 1080x1920 (9:16), as wallpaper for a vertical monitor. Place the main visual interest in the lower two-thirds and keep the top calm and simple.",
                "Create a vertical illustration, 1080x1920 (9:16), as wallpaper for a vertical monitor. Emphasize {{subjects}} in the lower two-thirds and keep the top calm and simple.")
        },
        ["camera"] = new()
        {
            ["closeabove"] = new(null,
                "frame {{subjects}} from the hips up so each face is large in the frame, from slightly above eye level with a subtle downward tilt"),
            ["portrait"] = new(null, "an eye-level head-and-shoulders close-up of {{subjects}}"),
            ["waist"] = new(null, "frame {{subjects}} from the waist up at eye level"),
            ["knees"] = new(null, "frame {{subjects}} from the knees up at eye level"),
            ["full"] = new(null, "keep {{subjects}} in full-body view with room around each silhouette, at eye level"),
            ["fullabove"] = new(null, "keep {{subjects}} in full-body view and look down from slightly above"),
            ["high"] = new("a high angle looking down over the setting", "a high angle looking down at {{subjects}}"),
            ["chestlow"] = new(null, "frame {{subjects}} from the chest up, looking up toward {{faces}} from slightly below eye level"),
            ["dutch"] = new("a dynamic, slightly tilted Dutch angle over the setting",
                "a dynamic, slightly tilted Dutch angle framing {{subjects}} from mid-thigh up"),
            ["selfie"] = new(null, "a gentle wide-angle selfie perspective at arm's length from slightly above {{subjects}}"),
            ["exp2-full-threequarter"] = new(null,
                "an eye-level full-body three-quarter view of {{subjects}}, with natural perspective and room around each figure"),
            ["exp2-seated-editorial"] = new(null,
                "an eye-level seated-editorial three-quarter composition of {{subjects}}, keeping {{faces}} and {{outfits}} readable"),
            ["exp2-back-threequarter"] = new(null,
                "an eye-level full-body three-quarter rear view of {{subjects}}, keeping facial profiles readable where visible"),
            ["exp2-pool-eye-level"] = new("a natural eye-level composition from beside the pool, without extreme perspective",
                "a natural eye-level composition from beside the pool, keeping {{faces}} and {{outfits}} readable on {{subjects}} without extreme perspective")
        },
        ["focus"] = new()
        {
            ["face"] = new(null, "Make {{faces}}, eyes and hair the primary visual focus for {{subjects}}. {{catFocus}} Give clothing a supporting visual role."),
            ["balanced"] = new("Balance the visual weight across the scene.",
                "Keep {{subjects}} fully readable. Give {{faces}} primary emphasis and {{outfits}} a supporting role."),
            ["outfit"] = new(null, "Make {{outfits}} on {{subjects}} the primary visual focus, emphasizing their existing fabric folds and details. Keep {{faces}} legible."),
            ["scenery"] = new("Render the setting with rich, believable detail, like a background painting from an anime film.",
                "Give scenery and {{subjects}} comparable visual emphasis. Keep the setting detailed and {{subjects}} legible.")
        },
        ["style"] = new()
        {
            ["ln2010"] = Shared("hand-drawn anime illustration look, like a 2010s light novel illustration. Clean thin lineart with slight line-weight variation, soft two-tone cel shading and a matte rendering finish. Avoid hyper-detailed textures and 3D-like rendering."),
            ["tvanime"] = Shared("modern TV-anime cel shading: crisp lineart, flat color fills with a single shadow tone, and a matte rendering finish."),
            ["chibi"] = new("chibi-inspired illustration style with simple rounded shapes and thick, soft lineart.",
                "chibi (super-deformed) style for {{subjects}}: an oversized head and a small rounded body per figure, simple shapes and thick soft lineart."),
            ["keyvisual"] = Shared("a polished anime key-visual rendering with detailed shading and glossy highlight rendering")
        },
        ["palette"] = new()
        {
            ["warm"] = new("a warm palette of golden and peach tones",
                "a warm palette with golden and peach tones, including natural variations in skin and hair"),
            ["cool"] = new("a cool palette of pale blues and blue-tinted dark values",
                "a cool palette of pale blue tones and bluish dark values, with cooler undertones in skin and hair"),
            ["night"] = Shared("a night-inspired palette of deep blues with restrained warm accents"),
            ["sunset"] = Shared("a sunset-inspired palette of orange and pink with soft tonal transitions"),
            ["exp2-coastal"] = new("a balanced coastal palette of turquoise, pale sand and warm natural tones"),
            ["exp2-lagoon"] = new("a fresh lagoon-green and ivory palette with natural tones"),
            ["exp2-coral-gold"] = Shared("a restrained coral-and-gold palette with warm light values and neutral dark values")
        },
        ["sceneLighting"] = new()
        {
            ["exp2-light-overcast"] = new("Lighting: even overcast daylight with soft contrast and accurate surface colors."),
            ["exp2-light-window-side"] = new("Lighting: soft lateral light with natural window-like diffusion, shaping the surfaces and contours of the setting.",
                "Lighting: soft lateral light with natural window-like diffusion, shaping {{faces}} and clothing on {{subjects}}."),
            ["exp2-light-back-rim"] = new("Lighting: soft backlighting with sufficient front fill to keep the details of the setting readable.",
                "Lighting: soft backlighting with sufficient front fill to keep {{faces}} and clothing readable on {{subjects}}."),
            ["exp2-light-amber-lamp"] = new("Lighting: warm amber lamplight with a soft neutral fill across the setting.",
                "Lighting: warm amber lamplight with a soft neutral fill for the face of each subject."),
            ["exp2-light-rose-cobalt"] = new("Lighting: restrained rose and cobalt studio accents balanced by a neutral key light over the setting.",
                "Lighting: restrained rose and cobalt studio accents balanced by a neutral key light on {{faces}}."),
            ["exp2-light-moon-fill"] = new("Lighting: cool moonlike edge light with soft neutral fill that preserves surface detail.",
                "Lighting: cool moonlike edge light with soft neutral fill that preserves facial and garment detail on {{subjects}}.")
        },
        ["coastalWeather"] = new()
        {
            ["exp2-weather-breeze"] = Shared("Coastal conditions: a light sea breeze.")
        }
    };

    static readonly HashSet<string> PoolBackgrounds =
        ["exp2-pool-infinity", "exp2-pool-villa", "exp2-pool-rooftop", "exp2-pool-mosaic"];

    [GeneratedRegex(@"\{\{(?<field>[A-Za-z][A-Za-z0-9]*(?:\.[A-Za-z]+)?)\}\}")] private static partial Regex Tokens();
    [GeneratedRegex(@",?\s*\{\{(?:focus\.bg|sceneLighting|coastalWeather|beachProps)\}\}")]
    private static partial Regex BackgroundReferences();

    string Background => selection.Values.GetValueOrDefault("background") ?? "";
    bool PlainBackground => Background is "transparent" or "white" or "tint";
    public HashSet<string> MascotTargets { get; } = new(StringComparer.Ordinal);

    sealed record Subject(string Text, string[] Ids)
    {
        public string Faces => Ids.Length == 1 ? "the face" : "the faces";
        public string Outfits => Ids.Length == 1 ? "the outfit" : "the outfits";
    }

    public string Compose()
    {
        var format = Field("format", 0);
        var background = Field("background", 0);
        var lighting = Field("sceneLighting", 0);
        var coastal = SceneEnvironmentContext.CoastalBackgrounds.Contains(Background);
        var weather = coastal ? Field("coastalWeather", 0) : "";
        var props = coastal ? Field("beachProps", 0) : "";
        var focus = Field("focus", 0);
        var camera = Field("camera", 0);
        var style = Field("style", 0);
        var palette = Field("palette", 0);
        ExplainDormant("coastalWeather", "The selected background has no coastal weather instructions.");
        ExplainDormant("beachProps", "The selected background has no beach prop instructions.");
        if (!fields.Contains("sceneAccentColor") && draft.Scene.Attributes.ContainsKey("sceneAccentColor"))
            Issue("sceneAccentColor", "The selected background and palette do not use the scene accent.");

        return string.Join("\n", new[]
        {
            Line("Format", format),
            background,
            lighting,
            weather,
            props,
            focus.Length == 0 ? "" : "Focus: " + Sentence(focus),
            camera.Length == 0 ? "" : "Camera: " + Sentence(camera),
            style.Length == 0 ? "" : "Style: " + Sentence(style),
            palette.Length == 0 ? "" : "Palette: " + Sentence(palette)
        }.Where(line => line.Length != 0));
    }

    string Field(string field, int depth)
    {
        if (depth > 12 || !SceneSelections.IsGlobal(field))
        {
            Issue(field, "Invalid or recursive scene template reference.", SceneIssueKind.Invalid);
            return "";
        }
        if (field == "sceneAccentColor") return SceneAccent();
        var variable = engine.Catalog.Vars[field];
        if (field == "sceneLighting" && PlainBackground && labels.Count == 0)
        {
            ExplainDormant(field, "A blank background without participants has nothing to light.");
            return "";
        }
        fields.Add(field);
        if (variable.Multi)
        {
            var selected = selection.Lists.GetValueOrDefault(field) ?? [];
            return string.Join("\n", variable.Options.Where(option => selected.Contains(option.Id))
                .Select(option => Render(SceneEnvironmentContext.BeachProp(Background, option.Id, option.En), null, depth)));
        }
        if (!SelectedOption(field, out var choice)) return "";
        if ((choice.Id is "exp2-pool-eye-level" or "exp2-light-pool-reflect") && !PoolBackgrounds.Contains(Background))
        {
            Issue(field, $"'{choice.Id}' requires a background with a swimming pool.");
            return "";
        }
        var contextual = Variants.GetValueOrDefault(field)?.GetValueOrDefault(choice.Id);
        if (field == "background")
        {
            var description = SceneEnvironmentContext.Background(Background, BackgroundReferences().Replace(choice.En, ""));
            return Render(description, null, depth);
        }
        if (choice.En.Length == 0)
            return field == "sceneLighting" ? SceneEnvironmentContext.DefaultLighting(Background) :
                field == "coastalWeather" ? SceneEnvironmentContext.DefaultWeather(Background) : "";
        if (contextual is null) return Render(choice.En, null, depth);
        var subject = ResolveSubject(field, out var unavailable, useEnvironmentWhenEmpty: contextual.Environment is not null);
        if (unavailable) return "";
        if (subject is null && contextual.Environment is null)
        {
            Issue(field, $"'{choice.Id}' needs at least one active participant in its target.");
            return "";
        }
        if (field == "camera" && !CameraApplies(choice.Id, subject)) return "";
        var text = subject is null ? contextual.Environment! : contextual.WithPeople ?? choice.En;
        var rendered = Render(text, subject, depth);
        if (field != "format" || choice.Id != "mascot" || subject is null) return rendered;
        MascotTargets.UnionWith(subject.Ids);
        var placements = subject.Ids.Where(id => actorContexts[id].MascotEdge is not null)
            .GroupBy(id => actorContexts[id].MascotEdge);
        return string.Join(" ", placements.Select(group =>
            $"Place {string.Join(" and ", group.Select(id => labels[id]))} at the {group.Key} edge of the frame.")
            .Prepend(rendered));
    }

    string Render(string template, Subject? subject, int depth)
    {
        var expanded = Tokens().Replace(template, match => match.Groups["field"].Value switch
        {
            "accentColor" => SceneAccent(),
            "subjects" when subject is not null => subject.Text,
            "faces" when subject is not null => subject.Faces,
            "outfits" when subject is not null => subject.Outfits,
            "catFocus" when subject is not null => CatFocus(subject),
            var dependency => Field(dependency, depth + 1)
        });
        return PromptEngine.Tidy(expanded);
    }

    bool CameraApplies(string id, Subject? subject)
    {
        if (subject is null) return true;
        if (id == "exp2-seated-editorial" && subject.Ids.Any(actor => !actorContexts[actor].Seated))
        {
            Issue("camera", $"'{id}' requires a seated pose for each targeted participant.");
            return false;
        }
        if ((id is "closeabove" or "portrait" or "waist" or "knees" or "chestlow" or "dutch" or "selfie" or "exp2-seated-editorial") &&
            subject.Ids.Any(MascotTargets.Contains))
        {
            Issue("camera", $"'{id}' crops participants who must be visible head to toe in the selected mascot format.");
            return false;
        }
        return true;
    }

    Subject? ResolveSubject(string field, out bool unavailable, bool useEnvironmentWhenEmpty)
    {
        unavailable = false;
        if (!draft.Scene.Targets.TryGetValue(field, out var target))
        {
            var ids = draft.ActiveCharacterIds.ToArray();
            return ids.Length switch
            {
                0 => null,
                1 => new("the participant", ids),
                _ => new("the participants", ids)
            };
        }
        if (target.Kind == "scene") return null;
        if (target.Kind == "character" && target.Id is { } id && labels.TryGetValue(id, out var label))
            return new(label, [id]);
        if (target.Kind == "interaction" && target.Id is { } interaction && effectiveInteractions.Contains(interaction))
        {
            var relation = draft.Interactions.Single(row => row.Id == interaction);
            var pair = $"{labels[relation.SourceId]} and {labels[relation.TargetId]}";
            return new(pair, [relation.SourceId, relation.TargetId]);
        }
        unavailable = labels.Count != 0 || !useEnvironmentWhenEmpty;
        var idText = selection.Values.GetValueOrDefault(field);
        Issue(field, unavailable
            ? $"'{idText}' requires an explicit active {target.Kind} target. The selected target is unavailable."
            : $"'{idText}' uses its environment wording while the selected {target.Kind} target is suspended.");
        return null;
    }

    string CatFocus(Subject subject)
    {
        var cats = subject.Ids.Where(catCharacters.Contains).Select(id => labels[id]).ToArray();
        return cats.Length == 0 ? "" : $"Include the cat ears of {string.Join(" and ", cats)} in that visual emphasis.";
    }

    bool SelectedOption(string field, out OptionDef choice)
    {
        var id = selection.Values.GetValueOrDefault(field);
        if (draft.Scene.Attributes.TryGetValue(field, out var raw) && (raw.ValueKind != JsonValueKind.String || raw.GetString() != id))
        {
            var normalized = new Selection();
            if (raw.ValueKind != JsonValueKind.String || !engine.Normalize(field, raw.GetString(), normalized) ||
                normalized.Values.GetValueOrDefault(field) != id)
            {
                choice = null!;
                return false; // The selection adapter reports the unknown value.
            }
        }
        choice = engine.Catalog.Vars[field].Find(id)!;
        if (choice is not null) return true;
        Issue(field, $"'{id}' has no reviewed contextual wording. Use a catalog option for 2.5 composition.");
        return false;
    }

    string SceneAccent()
    {
        const string field = "sceneAccentColor";
        fields.Add(field);
        if (!draft.Scene.Attributes.TryGetValue(field, out var raw)) return "a neutral color";
        var id = raw.ValueKind == JsonValueKind.String ? raw.GetString() : null;
        if (ColorWords.IsHex(id)) return ColorWords.Phrase(id!);
        if (engine.Catalog.Lists["colors"].FirstOrDefault(option => option.Id == id) is { } color) return color.En;
        Issue(field, "The stored scene accent is not a catalog color or hexadecimal color.", SceneIssueKind.Invalid);
        return "";
    }

    void ExplainDormant(string field, string reason)
    {
        if (fields.Contains(field) || !draft.Scene.Attributes.ContainsKey(field) ||
            string.IsNullOrWhiteSpace(engine.OptionText(field, selection))) return;
        var ids = selection.Lists.TryGetValue(field, out var options) ? string.Join(", ", options) : selection.Values[field];
        Issue(field, $"'{ids}' is retained. {reason}");
    }

    void Issue(string field, string reason, SceneIssueKind kind = SceneIssueKind.Inactive)
    {
        var issue = new SceneIssue(kind, field, reason);
        if (!issues.Contains(issue)) issues.Add(issue);
    }

    static string Sentence(string text) => text.EndsWith('.') ? text : text + ".";
    static string Line(string label, string text) => text.Length == 0 ? "" : label + ": " + Sentence(text);
}
