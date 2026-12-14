using System.IO;
using System.Text.Json;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.App;

/// <summary>Score fully materialized workbench choices. Each pose has its own defaults and
/// each prompt reaches its own variables, so one union of edges would leak inactive cues.</summary>
internal sealed class GraphDice
{
    sealed record Edge(string Scope, string From, string To, double Weight);
    sealed record Table(string Revision, string CatalogRef, Dictionary<string, Dictionary<string,string>> Fields, Edge[] Edges);
    readonly SceneComposer composer;
    readonly StudioWeightedSelection weighted;
    readonly Table table;
    readonly ILookup<string, Edge> index;
    internal string Revision => table.Revision;

    internal GraphDice(SceneComposer composer, StudioWeightedSelection weighted, byte[] checkpoint)
    {
        this.composer = composer;
        this.weighted = weighted;
        table = JsonSerializer.Deserialize<Table>(checkpoint, SceneDraft.Json) ?? throw new InvalidDataException("Missing weight table.");
        if (table.CatalogRef != composer.CatalogRef || table.Fields is null || !table.Fields.ContainsKey("prefabs.selection") ||
            table.Edges is not { Length: 2394 } ||
            table.Edges.Any(e => !double.IsFinite(e.Weight) || Math.Abs(e.Weight) > 1) ||
            table.Edges.DistinctBy(e => (e.Scope, e.From, e.To)).Count() != table.Edges.Length)
            throw new InvalidDataException("Invalid workbench weight checkpoint.");
        index = table.Edges.ToLookup(e => e.From, StringComparer.Ordinal);
    }

    internal bool Supports(string field) => table.Fields.ContainsKey("catalog." + field);

    Edge[] Active(Selection selection)
    {
        var vertices = new HashSet<string>();
        if (table.Fields["prefabs.selection"].TryGetValue(selection.PrefabId, out var pose)) vertices.Add(pose);
        foreach (var field in composer.Selections.Engine.Build(selection).Used)
        {
            if (!table.Fields.TryGetValue("catalog." + field, out var choices)) continue;
            if (selection.Values.TryGetValue(field, out var id) && choices.TryGetValue(id, out var vertex))
                vertices.Add(vertex);
            if (selection.Lists.TryGetValue(field, out var list))
                foreach (var item in list)
                    if (choices.TryGetValue(item, out var option)) vertices.Add(option);
        }
        return vertices.SelectMany(v => index[v]).Where(e => vertices.Contains(e.To)).ToArray();
    }

    internal sealed record Outcome(Selection Selection, int Eligible, int Evidence, double Spread);

    internal Outcome Draw(IEnumerable<Selection> choices, string mode, Random random)
    {
        var scores = new List<(Selection Value, double Score, int Count)>();
        double? temperature = null;
        foreach (var choice in choices)
        {
            var edges = Active(choice);
            var draft = composer.Selections.FromLegacy(JsonSerializer.SerializeToElement(choice.ToJson()), table.CatalogRef);
            // This is a fresh candidate, never a saved legacy scene. Only the
            // migrated fields participate in native scoring.
            draft.Legacy = null;
            var input = JsonSerializer.SerializeToElement(draft, SceneDraft.Json);
            var request = JsonSerializer.SerializeToElement(new
            {
                alternatives = new[] { new { id = "fixed", assignments = Array.Empty<object>() } },
                preferences = new { schemaVersion = "catgirl.scene-preferences/1", table.CatalogRef, table.Revision, edges },
                preferenceRevision = table.Revision, temperature = mode, seeds = new[] { 0 }
            }, SceneDraft.Json);
            var response = weighted.Sample(input, request);
            if (!response.GetProperty("complete").GetBoolean())
                throw new InvalidDataException("Incomplete weighted candidate: " + response.GetProperty("candidates")[0].GetProperty("reasons"));
            if (response.GetProperty("status").GetString() != "SAT") continue;
            var summary = response.GetProperty("candidates")[0].GetProperty("breakdown");
            var t = response.GetProperty("sampling").GetProperty("temperature");
            temperature = t.ValueKind == JsonValueKind.Null ? null : t.GetDouble();
            scores.Add((choice, summary.GetProperty("score").GetDouble(), summary.GetProperty("contributionCount").GetInt32()));
        }
        if (scores.Count == 0) throw new InvalidDataException("No eligible workbench candidate.");
        // Join independent native scores into a single categorical draw, even for
        // sets larger than the 64 alternatives of an individual scene request.
        var max = scores.Max(s => s.Score);
        var masses = scores.Select(s => temperature is double t ? Math.Exp((s.Score - max) / t) : 1.0).ToArray();
        var draw = random.NextDouble() * masses.Sum();
        int i = 0;
        while (i + 1 < scores.Count && draw >= masses[i]) draw -= masses[i++];
        return new(scores[i].Value, scores.Count, scores[i].Count, max - scores.Min(s => s.Score));
    }
}
