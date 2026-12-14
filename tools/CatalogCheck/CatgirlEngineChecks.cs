using System.Text.Json;
using System.Text.Json.Nodes;
using CatgirlsStudio.Core;
using CatgirlsStudio.Engine;

internal static class CatgirlEngineChecks
{
    public static void Run(SceneComposer composer, PackagedCatgirlEngine engine, List<string> problems, string? historicalBatch)
    {
        var draft = composer.New();
        var id = draft.ActiveCharacterIds.Single();
        var actor = draft.Characters[id];
        actor.Pose = new("idle");
        actor.Attributes["idlePose"] = JsonSerializer.SerializeToElement("front");
        composer.SelectAction(draft, id, "walk");
        using var result = engine.Catalog.Query(draft.Serialize(), JsonSerializer.Serialize(new
        {
            owner = id, mode = "count",
            scopes = new[] { new { field = "attributes.idlePose", values = new[] { "front", "behind" } } }
        }));
        var query = result.RootElement;
        if (query.GetProperty("status").GetString() != "SAT" || !query.GetProperty("countExact").GetBoolean() ||
            query.GetProperty("effectiveCount").GetString() != "1")
            problems.Add("Catgirl Engine scoped walk count differs from the 2.5.2 result.");

        composer.SelectAction(draft, id, "read");
        composer.SelectActionComplement(draft, id, "turn-page");
        actor.Locks.Add("action.action2Id");
        var locked = draft.Serialize();
        try
        {
            composer.SelectAction(draft, id, "photograph");
            problems.Add("Catgirl Engine accepted a change to a locked action complement.");
        }
        catch (CatgirlEngineException) when (draft.Serialize() == locked) { }
        actor.Locks.Clear();
        composer.SelectActionComplement(draft, id, null);
        if (actor.Action?.Action2Id is not null)
            problems.Add("Catgirl Engine did not clear the explicitly unset action complement.");

        if (historicalBatch is not null)
            VerifyHistorical(composer, historicalBatch, problems);
        Console.WriteLine($"Catgirl Engine consumer identity: {JsonSerializer.Serialize(engine.Identity)}");
    }

    private static void VerifyHistorical(SceneComposer composer, string path, List<string> problems)
    {
        var count = 0;
        var olderRaw = 0;
        foreach (var manifest in Directory.EnumerateFiles(path, "*.json"))
        {
            using var entry = JsonDocument.Parse(File.ReadAllBytes(manifest));
            if (entry.RootElement.ValueKind != JsonValueKind.Object ||
                !entry.RootElement.TryGetProperty("draft", out var original))
                continue;
            var draft = SceneDraft.Parse(original.GetRawText());
            var previous = draft.Serialize();
            var updated = composer.UpgradeDraft(draft);
            var expected = (JsonObject)JsonNode.Parse(original.GetRawText())!;
            expected["catalogRef"] = composer.CatalogRef;
            if (draft.CatalogRef != SceneCatalog.Historical252CatalogRef || draft.Serialize() != previous ||
                !JsonNode.DeepEquals(expected, JsonNode.Parse(updated.Serialize())) ||
                !ReferenceEquals(composer.UpgradeDraft(updated), updated))
                problems.Add($"Catgirl Engine historical catalog rebase failed for {Path.GetFileName(manifest)}.");
            if (entry.RootElement.GetProperty("rawDraft").GetProperty("catalogRef").GetString() == SceneCatalog.Studio251CatalogRef)
                olderRaw++;
            count++;
        }
        if (count != 80 || olderRaw != 50)
            problems.Add($"Catgirl Engine historical catalog batch expected 80 drafts and found {count}, with {olderRaw} older raw drafts.");
        var unknown = composer.New();
        unknown.CatalogRef = "sha256:" + new string('f', 64);
        if (!ReferenceEquals(unknown, composer.UpgradeDraft(unknown)) ||
            !composer.Build(unknown).Issues.Any(issue => issue.Kind == SceneIssueKind.Invalid && issue.Scope == "catalogRef"))
            problems.Add("Catgirl Engine accepted an unknown catalog reference.");
        Console.WriteLine($"Catgirl Engine historical rebase: {count} drafts; {olderRaw} older raw drafts retained in source manifests.");
    }
}
