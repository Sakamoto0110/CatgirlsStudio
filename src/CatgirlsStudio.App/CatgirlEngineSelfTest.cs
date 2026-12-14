using System.IO;
using System.Text.Json;
using CatgirlsStudio.Core;
using CatgirlsStudio.Engine;

namespace CatgirlsStudio.App;

internal static class CatgirlEngineSelfTest
{
    public static int Run(MainWindow main, SceneComposer composer, PackagedCatgirlEngine engine, string report)
    {
        object result;
        var exitCode = 0;
        try
        {
            if (!main.Studio.Gen.Api.Fake) throw new InvalidOperationException("The SDK smoke test requires fake transport.");
            VerifyWorkbench(main.Bench);
            var window = main.ShowScenes();
            var draft = composer.New();
            var id = draft.ActiveCharacterIds.Single();
            draft.Characters[id].Pose = new("idle");
            draft.Characters[id].Attributes["idlePose"] = JsonSerializer.SerializeToElement("front");
            composer.SelectAction(draft, id, "walk");
            window.Open(draft);
            var composition = window.Composition;
            if (!composition.Valid || composition.EffectiveActions?[id] != "walk" ||
                !composition.Text.Contains("natural step", StringComparison.Ordinal))
                throw new InvalidOperationException("The scene window did not compose the native walk selection.");

            using var query = engine.Catalog.Query(composition.Document, JsonSerializer.Serialize(new
            {
                owner = id, mode = "count",
                scopes = new[] { new { field = "attributes.idlePose", values = new[] { "front", "behind" } } }
            }));
            var count = query.RootElement;
            if (count.GetProperty("status").GetString() != "SAT" || !count.GetProperty("countExact").GetBoolean() ||
                count.GetProperty("effectiveCount").GetString() != "1")
                throw new InvalidOperationException("The native walk query did not preserve scoped applicability.");

            draft.Characters[id].Locks.Add("pose.prefabId");
            window.Open(draft);
            if (window.Composition.EffectiveActions?.ContainsKey(id) != false ||
                draft.Characters[id].Action?.ActionId != "walk" ||
                !window.Composition.Issues.Any(issue => issue.Kind == SceneIssueKind.Inactive && issue.Scope == id + "/action"))
                throw new InvalidOperationException("The scene window did not retain the action disabled by the pose lock.");

            var historical = draft.Clone();
            historical.CatalogRef = SceneCatalog.Historical252CatalogRef;
            var historicalJson = historical.Serialize();
            window.Open(historical);
            if (historical.Serialize() != historicalJson || window.Draft.Serialize() != draft.Serialize())
                throw new InvalidOperationException("The scene window's historical rebase changed more than the catalog reference.");

            draft.Characters[id].Locks.Clear();
            var other = composer.Selections.AddCharacter(draft);
            other.Pose = new("idle");
            other.Attributes["idlePose"] = JsonSerializer.SerializeToElement("neutral");
            composer.SelectAction(draft, id, "read");
            draft.Interactions.Add(new() { Id = "point", SourceId = id, TargetId = draft.ActiveCharacterIds[1], TypeId = "point-out" });
            window.Open(draft);
            var conflict = window.Composition;
            if (conflict.Valid || conflict.EffectiveActions?.Count != 0 || conflict.EffectiveInteractions?.Count != 0 ||
                conflict.Issues.Count(issue => issue.Kind == SceneIssueKind.Invalid && issue.Detail.StartsWith("'hands'", StringComparison.Ordinal)) != 2)
                throw new InvalidOperationException("The scene window did not expose both native resource conflicts.");

            var active = draft.ActiveCharacterIds.ToArray();
            var imported = draft.Clone();
            composer.Activate(imported, [id]);
            const string third = "third-fixture";
            imported.Characters.Add(third, new CharacterDraft { Alias = "Kira" });
            composer.Activate(imported, [.. active, third]);
            var original = imported.Serialize();
            window.Open(imported);
            var queued = window.Queue.Jobs.Count;
            window.Enqueue();
            if (!window.OverCapacity || window.Queue.Jobs.Count != queued || window.Draft.Serialize() != original)
                throw new InvalidOperationException("The scene window changed an over-capacity imported draft or queued work for it.");

            result = new { status = "passed", transport = "simulated", identity = engine.Identity, query = count.Clone(),
                historicalRebase = "catalogRef-only", resourceConflictDiagnostics = 2, workbenchConstraints = "passed",
                overCapacityImport = "preserved" };
        }
        catch (Exception error)
        {
            exitCode = 1;
            result = new { status = "failed", identity = engine.Identity, error = error.ToString() };
        }
        File.WriteAllText(report, JsonSerializer.Serialize(result, SceneDraft.Json));
        return exitCode;
    }

    private static void VerifyWorkbench(Workbench workbench)
    {
        var before = workbench.Sel.Clone();
        workbench.Lock(["hairColor", OutfitEngine.Var]);
        workbench.RandomizeAll();
        var after = workbench.Sel;
        static IEnumerable<KeyValuePair<string, string>> Wardrobe(Selection selection) =>
            selection.Values.Where(row => SceneSelections.IsOutfit(row.Key));
        if (after.Values.GetValueOrDefault("hairColor") != before.Values.GetValueOrDefault("hairColor") ||
            after.Values.GetValueOrDefault(PromptEngine.SpeciesVar) != before.Values.GetValueOrDefault(PromptEngine.SpeciesVar) ||
            !Wardrobe(after).SequenceEqual(Wardrobe(before)))
            throw new InvalidOperationException("The workbench roll did not retain the locked selection and species.");

        var mode = workbench.Outfit.Mode(after).Id;
        workbench.Randomize(OutfitEngine.Var);
        if (workbench.Outfit.Mode(workbench.Sel).Id != mode)
            throw new InvalidOperationException("The outfit roll changed the active outfit mode.");

        var pose = workbench.Sel.PrefabId;
        workbench.RandomPose();
        if (workbench.Sel.PrefabId == pose ||
            workbench.Sel.Values.GetValueOrDefault("hairColor") != before.Values.GetValueOrDefault("hairColor"))
            throw new InvalidOperationException("The pose roll did not honor its candidate pool and the locked selection.");

        var persisted = new HashSet<string>(["attributes.hairColor", "pose.prefabId", "outfit.slots.legs.pieceId"],
            StringComparer.Ordinal);
        var editor = workbench.SelectionRules.EditorLocks(persisted).ToHashSet(StringComparer.Ordinal);
        editor.Remove("hairColor");
        editor.Add("eyeColor");
        workbench.SelectionRules.MergeEditorLocks(persisted, editor);
        if (!persisted.SetEquals(["eyeColor", "pose.prefabId", "outfit.slots.legs.pieceId"]))
            throw new InvalidOperationException("The editor overwrite modified unrelated locks or rewrote their stored paths.");
    }
}
