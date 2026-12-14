using System.Security.Cryptography;
using System.Text.Json;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.Engine;

/// <summary>Adapts the original legacy JSON sources to the SDK's graph envelope for workbench operations.</summary>
public sealed class LegacyWorkbenchGraph : IStudioGraphTransport, IDisposable
{
    private const string Schema = "catgirl.scene-catalog/1";
    private readonly NativeCatalog catalog;

    private LegacyWorkbenchGraph(NativeCatalog catalog) => this.catalog = catalog;

    public static LegacyWorkbenchGraph Open(NativeIdentity library, byte[] source, byte[] outfits, byte[] prefabs)
    {
        var rules = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = Schema,
            fieldScopes = new { },
            sceneContext = new { },
            backgroundFields = new { },
            actions = Array.Empty<object>(),
            action2 = Array.Empty<object>(),
            interactionTypes = Array.Empty<object>(),
            responseTypes = Array.Empty<object>(),
            scenePresets = Array.Empty<object>()
        });
        var files = new Dictionary<string, byte[]>
        {
            ["catalog"] = source, ["outfits"] = outfits, ["prefabs"] = prefabs, ["scene25"] = rules
        };
        var sources = files.ToDictionary(pair => pair.Key,
            pair => new { sha256 = Hash(pair.Value), bytes = pair.Value.Length });
        var fingerprints = sources.ToDictionary(pair => pair.Key + ".json", pair => pair.Value.sha256);

        var vertices = new List<Vertex> { new("dataset", "", "", "object", 0, null) };
        var edges = new List<Edge>();
        foreach (var (name, bytes) in files)
        {
            var offset = bytes.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
            using var document = JsonDocument.Parse(bytes.AsMemory(offset));
            AddNode(vertices, edges, "dataset", name + "#", name, name, document.RootElement, 1);
        }
        var statistics = new
        {
            vertices = vertices.Count,
            edges = edges.Count,
            dimensions = 0,
            maximumDepth = vertices.Max(vertex => vertex.depth),
            enumeratedCardinalitySum = 0,
            maxDimensionCardinality = 0
        };
        var graph = JsonSerializer.SerializeToUtf8Bytes(new
        {
            contract = "catgirl.graph/1", root = "dataset", sources, vertices, edges,
            dimensions = Array.Empty<object>(), statistics
        });
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = Schema, catalogRef = SceneCatalog.Reference(fingerprints),
            files = fingerprints, graphSha256 = Hash(graph), statistics
        });
        return new(NativeCatalog.Open(library.Path, library.Sha256, library.Version, manifest, graph, rules));
    }

    public JsonElement Execute(string operation, JsonElement input, JsonElement? request = null)
    {
        // Studio's variant builder shares the NPC rule dispatch. Scene and weight dispatch stay on 2.5.
        if (operation is not ("studioSelection" or "studioOutfit" or "studioNpc"))
            throw new ArgumentOutOfRangeException(nameof(operation));
        using var result = catalog.ExecuteStudio(operation, input, request);
        return result.RootElement.Clone();
    }

    public void Dispose() => catalog.Dispose();

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private sealed record Vertex(string id, string source, string member, string type, int depth, JsonElement? value)
    {
        public string kind => depth == 0 ? "root" : "source";
        public string label => member;
        public string pointer => "";
        public string group => "";
        public string sourceId => "";
    }

    private sealed record Edge(string from, string to)
    {
        public string type => "contains";
        public string qualifier => "";
        public double weight => 1;
    }

    private static void AddNode(List<Vertex> vertices, List<Edge> edges, string parent, string id,
        string source, string member, JsonElement value, int depth)
    {
        var type = value.ValueKind is JsonValueKind.True or JsonValueKind.False ? "boolean" :
            value.ValueKind.ToString().ToLowerInvariant();
        vertices.Add(new(id, source, member, type, depth,
            value.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? null : value.Clone()));
        edges.Add(new(parent, id));
        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in value.EnumerateObject())
                AddNode(vertices, edges, id, "node:" + vertices.Count, source, property.Name, property.Value, depth + 1);
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
                AddNode(vertices, edges, id, "node:" + vertices.Count, source, "", item, depth + 1);
        }
    }
}
