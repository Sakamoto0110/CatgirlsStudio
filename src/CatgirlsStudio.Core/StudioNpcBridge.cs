using System.Runtime.CompilerServices;
using System.Text.Json;

namespace CatgirlsStudio.Core;

/// <summary>Adapts NPC and variant selections to the Studio rule operation.</summary>
public sealed class StudioNpcBridge
{
    private static readonly ConditionalWeakTable<Catalog, StudioNpcBridge> Catalogs = new();
    private readonly IStudioGraphTransport transport;
    private readonly string model;

    private StudioNpcBridge(IStudioGraphTransport transport, string model) =>
        (this.transport, this.model) = (transport, model);

    public static void Configure(Catalog catalog, IStudioGraphTransport transport, string outfitModel) =>
        Catalogs.Add(catalog, new StudioNpcBridge(transport, outfitModel));

    public static StudioNpcBridge For(Catalog catalog) =>
        Catalogs.TryGetValue(catalog, out var bridge) ? bridge :
            throw new InvalidOperationException("No Studio NPC rules are configured for this catalog.");

    internal Selection RestoreLook(JsonElement look) =>
        ReadSelection(Execute(Legacy(look), new { operation = "restoreLook", model }).GetProperty("selection"));

    public Selection? SourceSelection(Selection current, JsonElement source)
    {
        var selection = Execute(Pack(current), new { operation = "sourceSelection", model, stored = Legacy(source) })
            .GetProperty("selection");
        return selection.ValueKind == JsonValueKind.Null ? null : ReadSelection(selection);
    }

    internal Selection WithPose(Selection look, string prefabId) =>
        ReadSelection(Execute(Pack(look), new { operation = "withPose", model, prefabId }).GetProperty("selection"));

    internal Selection Portrait(Selection look, string camera) =>
        ReadSelection(Execute(Pack(look), new { operation = "portrait", model, camera }).GetProperty("selection"));

    internal Selection WithValue(Selection selection, string axis, string id) =>
        ReadSelection(Execute(Pack(selection), new { operation = "withValue", model, axis, id }).GetProperty("selection"));

    internal string[] IdentityChanges(Selection from, Selection target) =>
        Strings(Execute(Pack(from), new { operation = "identityChanges", model, target = Pack(target) }).GetProperty("fields"));

    public string[] IdentityLocks() =>
        Strings(Execute(null, new { operation = "identityLocks", model }).GetProperty("fields"));

    internal void CopyIdentity(Selection from, Selection into)
    {
        var writes = Execute(Pack(from), new { operation = "copyIdentity", model }).GetProperty("writes");
        foreach (var row in writes.EnumerateArray())
        {
            var key = row.GetProperty("field").GetString()!;
            if (row.TryGetProperty("list", out var list))
            {
                into.Lists[key] = Strings(list).ToList();
                continue;
            }
            if (row.TryGetProperty("value", out var value)) into.Values[key] = value.GetString()!;
            if (row.GetProperty("custom").GetString() is { } text) into.Custom[key] = text;
            else into.Custom.Remove(key);
        }
    }

    public string[] Options(Selection selection, string axis, bool npc) =>
        Strings(Execute(Pack(selection), new { operation = "options", model, axis, context = Context(npc) }).GetProperty("ids"));

    public string? Current(Selection selection, string axis, bool npc) =>
        Execute(Pack(selection), new { operation = "current", model, axis, context = Context(npc) }).GetProperty("id").GetString();

    public string? Unavailable(string axis, bool editing, IEnumerable<string> reached) =>
        Execute(null, new { operation = "unavailable", model, axis, editing, reached }).GetProperty("reason").GetString();

    public IReadOnlyList<PlannedVariant> Plan(Selection selection, string axis, IEnumerable<string> picked,
        bool npc, bool editing = false, IEnumerable<string>? locks = null)
    {
        var entries = Execute(Pack(selection), new
        {
            operation = "plan", model, axis, picked, context = Context(npc), editing, locks
        }).GetProperty("entries");
        return entries.EnumerateArray().Select(row => new PlannedVariant(row.GetProperty("id").GetString()!,
            row.GetProperty("method").GetString()!, ReadSelection(row.GetProperty("selection")))).ToArray();
    }

    private JsonElement Execute(object? input, object request) =>
        transport.Execute("studioNpc", JsonSerializer.SerializeToElement(input), JsonSerializer.SerializeToElement(request));

    private static string Context(bool npc) => npc ? "npc" : "workbench";

    private static object Pack(Selection selection) =>
        new { prefabId = selection.PrefabId, values = selection.Values, lists = selection.Lists, custom = selection.Custom };

    private static object? Legacy(JsonElement input)
    {
        if (input.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        // Match legacy import even when a saved selector repeats a member that writes an alias.
        var prefabId = input.ValueKind == JsonValueKind.Object && input.TryGetProperty("prefabId", out var prefab) &&
            prefab.ValueKind == JsonValueKind.String ? prefab.GetString() : null;
        return new { prefabId, values = LegacyRows(input, "values"), custom = LegacyRows(input, "custom") };
    }

    private static object[]? LegacyRows(JsonElement input, string key) =>
        input.ValueKind == JsonValueKind.Object && input.TryGetProperty(key, out var map) && map.ValueKind == JsonValueKind.Object
            ? map.EnumerateObject().Select(row => (object)new { key = row.Name, value = row.Value }).ToArray()
            : null;

    private static Selection ReadSelection(JsonElement row) => new()
    {
        PrefabId = row.GetProperty("prefabId").GetString()!,
        Values = row.GetProperty("values").Deserialize<Dictionary<string, string>>()!,
        Lists = row.GetProperty("lists").Deserialize<Dictionary<string, List<string>>>()!,
        Custom = row.GetProperty("custom").Deserialize<Dictionary<string, string>>()!
    };

    private static string[] Strings(JsonElement array) => array.Deserialize<string[]>()!;

    public sealed record PlannedVariant(string Id, string Method, Selection Selection);
}
