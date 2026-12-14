using System.Text.Json;
using System.Text.RegularExpressions;
using CatgirlsStudio.Core;

internal static class SceneIndependenceChecks
{
    internal sealed record Probe(string Selection, string[] PermittedChanges, string[] ActualChanges);

    public static IReadOnlyList<Probe> Run(PromptEngine engine, SceneComposer composer, List<string> problems)
    {
        var probes = new List<Probe>();
        var baseline = composer.New();
        _ = composer.Selections.AddCharacter(baseline);
        var a = baseline.ActiveCharacterIds[0];
        var b = baseline.ActiveCharacterIds[1];
        baseline.Characters[a].Pose = new("idle");
        baseline.Characters[b].Pose = new("idle");
        Set(baseline.Scene.Attributes, "format", "square");
        Set(baseline.Scene.Attributes, "background", "exp2-beach-black");
        Set(baseline.Scene.Attributes, "sceneLighting", "exp2-light-softbox");
        Set(baseline.Scene.Attributes, "focus", "balanced");
        Set(baseline.Scene.Attributes, "camera", "full");
        Set(baseline.Characters[a].Attributes, "idlePose", "neutral");
        Set(baseline.Characters[a].Attributes, "expression", "neutral");
        Set(baseline.Characters[a].Attributes, "gaze", "viewer");
        Set(baseline.Characters[a].Attributes, "vibe", "cozy");
        Set(baseline.Characters[a].Attributes, "hairColor", "honey");

        const string pose = "Participant 1/Pose";
        const string expression = "Participant 1/Expression";
        const string gaze = "Participant 1/Gaze";
        void Change(string selection, string[] allowed, Action<SceneDraft> alter,
            Func<SceneComposition, bool>? applies = null, string? required = null, SceneDraft? start = null)
        {
            var initial = start ?? baseline;
            var updated = initial.Clone();
            alter(updated);
            var next = composer.Build(updated);
            var changed = ContextCoverageChecks.VerifyChangedComponents(selection, composer.Build(initial), next,
                allowed, problems, required);
            probes.Add(new(selection, allowed, changed));
            if (!next.Valid || applies?.Invoke(next) == false || next.Document != updated.Serialize())
                problems.Add($"independence: {selection} did not honor semantic scope or preserve its input");
        }
        static bool Scoped(SceneComposition result, string field, string reason) => result.Issues.Any(issue =>
            issue.Scope == field && issue.Kind == SceneIssueKind.Inactive && issue.Detail.Contains(reason, StringComparison.Ordinal));
        static string PoseLine(SceneComposition result) => result.Text.Split('\n')
            .FirstOrDefault(line => line.StartsWith("Pose: ", StringComparison.Ordinal)) ?? "";
        static bool LocationFree(SceneComposition result) => !Regex.IsMatch(PoseLine(result),
            @"\b(?:shoreline|poolside|swimming pool|beach|lagoon|waterline|pier|boardwalk|tide pools|courtyard|city|classroom|school gate|rainy street|snowflakes)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        foreach (var prefab in engine.Catalog.Prefabs)
            Change("pose prefab " + prefab.Id, [pose, expression, gaze],
                draft => draft.Characters[a].Pose = new(prefab.Id), LocationFree);
        foreach (var field in new[] { "idlePose", "mascotPose", "expression", "gaze", "vibe" })
        {
            var initial = baseline.Clone();
            if (field == "mascotPose") initial.Characters[a].Pose = new("mascote");
            var allowed = field switch
            {
                "vibe" => new[] { "Participant 1/Mood" },
                "expression" or "gaze" => [expression, gaze],
                _ => [pose, expression, gaze]
            };
            foreach (var option in engine.Catalog.Vars[field].Options)
                Change($"{field}/{option.Id}", allowed, draft => Set(draft.Characters[a].Attributes, field, option.Id),
                    LocationFree, start: initial);
        }

        Change("independent background geometry", ["Background"],
            draft => Set(draft.Scene.Attributes, "background", "studio-velvet"), result =>
                result.Text.Contains("deep burgundy velvet curtains", StringComparison.Ordinal) &&
                !result.Text.Contains("diffused warm light", StringComparison.Ordinal), "Background");
        Change("independent subject palette grading", ["Palette"],
            draft => Set(draft.Scene.Attributes, "palette", "night"), result =>
                result.Text.Contains("deep blues", StringComparison.Ordinal) &&
                !result.Text.Contains("rim light", StringComparison.Ordinal), "Palette");
        Change("independent lighting", ["Lighting"],
            draft => Set(draft.Scene.Attributes, "sceneLighting", "exp2-light-back-rim"), result =>
                result.Text.Contains("soft backlighting", StringComparison.Ordinal), "Lighting");
        Change("independent gaze", [gaze], draft => Set(draft.Characters[a].Attributes, "gaze", "off-camera"),
            result => result.Text.Contains("Gaze: looking just beside the camera", StringComparison.Ordinal), gaze);
        Change("independent hair", ["Participant 1/Appearance"], draft => Set(draft.Characters[a].Attributes, "hairColor", "platinum"),
            result => result.Text.Contains("platinum", StringComparison.Ordinal), "Participant 1/Appearance");
        Change("declared reading action", ["Participant 1/Action", pose, gaze], draft => draft.Characters[a].Action = new() { ActionId = "read" },
            result => result.Text.Contains("Action: Reads a book.", StringComparison.Ordinal), "Participant 1/Action");
        Change("directed interaction", ["Interactions in the same moment"], draft => draft.Interactions.Add(new()
            { Id = "audit-talk", SourceId = a, TargetId = b, TypeId = "talk-to" }),
            result => result.Text.Contains("Participant 1 speaks to Participant 2", StringComparison.Ordinal),
            "Interactions in the same moment");

        var supports = baseline.Clone();
        supports.Characters[a].Pose = new("exp2-pf-sport-pier");
        Change("authored pier contact follows its declared background", ["Background", "Coastal conditions", pose],
            draft => Set(draft.Scene.Attributes, "background", "exp2-beach-pier"), result =>
                PoseLine(result).Contains("hand rests lightly on the pier railing", StringComparison.Ordinal) &&
                !Scoped(result, a + "/pose", "requires a compatible background"), pose, supports);
        Change("pose cannot add a pier to a different background", [pose],
            draft => draft.Characters[a].Pose = new("exp2-pf-sport-pier"), result =>
                Scoped(result, a + "/pose", "requires a compatible background") && LocationFree(result), pose);

        Change("seated editorial camera cannot assign a pose", ["Camera"],
            draft => Set(draft.Scene.Attributes, "camera", "exp2-seated-editorial"), result =>
                Scoped(result, "camera", "requires a seated pose") && !result.Text.Contains("Camera: ", StringComparison.Ordinal));
        var seated = baseline.Clone();
        seated.Characters[a].Pose = new("ed-stool");
        seated.Scene.Targets["camera"] = new("character", a);
        Change("camera uses declared seated subject", ["Camera"],
            draft => Set(draft.Scene.Attributes, "camera", "exp2-seated-editorial"), result =>
                result.Text.Contains("three-quarter composition of Participant 1", StringComparison.Ordinal), "Camera", seated);
        var mascot = baseline.Clone();
        Set(mascot.Scene.Attributes, "composition", "mascot");
        Change("mascot head-to-toe constraint rejects conflicting crop", ["Camera"],
            draft => Set(draft.Scene.Attributes, "camera", "portrait"), result =>
                Scoped(result, "camera", "must be visible head to toe") && !result.Text.Contains("Camera: ", StringComparison.Ordinal), "Camera", mascot);
        var independentTargets = mascot.Clone();
        independentTargets.Scene.Targets["camera"] = new("character", b);
        independentTargets.Scene.Targets["composition"] = new("character", a);
        Change("nonoverlapping mascot and portrait targets", ["Camera", "Participant 2/Appearance"],
            draft => Set(draft.Scene.Attributes, "camera", "portrait"), result =>
                result.Text.Contains("head-and-shoulders close-up of Participant 2", StringComparison.Ordinal), "Camera", independentTargets);
        var mascotPose = baseline.Clone();
        mascotPose.Characters[a].Pose = new("mascote");
        Set(mascotPose.Characters[a].Attributes, "mascotPose", "hang");
        Change("mascot edge is a declared composition constraint", ["Composition"],
            draft => Set(draft.Scene.Attributes, "composition", "mascot"), result =>
                result.Text.Contains("Place Participant 1 at the top edge of the frame", StringComparison.Ordinal) &&
                !PoseLine(result).Contains("edge of the frame", StringComparison.Ordinal), "Composition", mascotPose);
        Change("mascot pose cannot constrain frame outside mascot composition", [pose],
            draft => Set(draft.Characters[a].Attributes, "mascotPose", "hang"), result =>
                Scoped(result, a + "/pose", "top frame-edge placement requires the mascot composition") &&
                !result.Text.Contains("edge of the frame", StringComparison.Ordinal), pose, start: WithMascotPose());
        SceneDraft WithMascotPose()
        {
            var draft = baseline.Clone();
            draft.Characters[a].Pose = new("mascote");
            Set(draft.Characters[a].Attributes, "mascotPose", "stand");
            return draft;
        }
        Change("explicit eye closure overrides open-eye expression cues", [gaze, expression],
            draft => Set(draft.Characters[a].Attributes, "gaze", "closed"), result =>
                result.Text.Contains("Gaze: eyes closed.", StringComparison.Ordinal) &&
                result.Text.Split('\n').First(line => line.StartsWith("Expression: ", StringComparison.Ordinal))
                    .Contains("no blush", StringComparison.Ordinal), gaze);

        var streamer = baseline.Clone();
        Set(streamer.Characters[a].Attributes, "theme", "streamer");
        Set(streamer.Characters[a].Attributes, "streamProp", "none");
        Change("RGB effect cannot invent a streaming setup", [],
            draft => Set(draft.Characters[a].Attributes, "streamProp", "rgb"), result =>
                Scoped(result, a + "/streamProp", "requires a declared streaming setup"), start: streamer);

        Console.WriteLine($"Semantic independence: {probes.Count} actor, dependency and one-selection mutation checks.");
        return probes;
    }

    static void Set(Dictionary<string, JsonElement> attributes, string field, string value) =>
        attributes[field] = JsonSerializer.SerializeToElement(value);
}
