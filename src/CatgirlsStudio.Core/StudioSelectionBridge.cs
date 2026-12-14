using System.Text.Json;
using System.Text.Json.Nodes;

namespace CatgirlsStudio.Core;

/// <summary>Adapts Studio selections and their edits to the native selection operation.</summary>
public sealed class StudioSelectionBridge(IStudioGraphTransport transport, string? outfitModel = null)
{
    public Selection Defaults(string? prefabId = null) =>
        Edit("defaults", null, new { prefabId });

    public string ResolvePrefab(string? prefabId) =>
        Execute("resolvePrefab", null, new { prefabId }).GetProperty("prefabId").GetString()!;

    public Selection ReadLegacy(JsonElement input)
    {
        // Enumerate legacy members in source order, including repeated names that can write aliases.
        var prefabId = input.ValueKind == JsonValueKind.Object && input.TryGetProperty("prefabId", out var prefab) &&
            prefab.ValueKind == JsonValueKind.String ? prefab.GetString() : null;
        return Edit("readLegacy", new { prefabId, values = LegacyRows(input, "values"), custom = LegacyRows(input, "custom") },
            new { });
    }

    public Selection Restore(Selection stored) => Edit("restore", stored, new { });

    public Selection Resolve(Selection current, Selection stored) =>
        Edit("resolve", current, new { stored = Pack(stored) });

    public bool Normalize(string field, object? raw, Selection into)
    {
        var value = raw switch
        {
            string text => (object)text,
            IEnumerable<string> list => list.ToArray(),
            _ => null
        };
        return ApplyNormalized(field, JsonSerializer.SerializeToElement(value), into);
    }

    public bool ApplyDefault(string field, JsonElement raw, Selection into) =>
        Normalize(field, raw.ValueKind switch
        {
            JsonValueKind.String => raw.GetString(),
            JsonValueKind.Array => raw.EnumerateArray().Select(item => item.GetString() ?? "").ToArray(),
            _ => null
        }, into);

    public Selection WithPose(Selection selection, IEnumerable<string> locks, string prefabId) =>
        Edit("withPose", selection, new { locks, prefabId });

    public Selection ApplyPreset(Selection selection, IEnumerable<string> locks, string prefabId, bool scene)
    {
        var result = Execute("applyPreset", Pack(selection), new { locks, prefabId, scene });
        if (!result.GetProperty("accepted").GetBoolean())
            throw new ArgumentException("Unknown preset.", nameof(prefabId));
        return ReadResult(result);
    }

    public IReadOnlyList<AppearanceWrite> CopyAppearance(Selection source, IEnumerable<string> locks,
        IEnumerable<string> fields) =>
        Execute("copyAppearance", Pack(source), new { locks, fields }).GetProperty("writes").EnumerateArray()
            .Select(row => new AppearanceWrite(row.GetProperty("field").GetString()!,
                row.GetProperty("value").GetString()!, row.GetProperty("custom").GetString())).ToArray();

    public Selection ApplyVariant(Selection selection, IEnumerable<string> locks, string field, string value) =>
        Edit("applyVariant", selection, new { locks, field, value });

    public Selection SetValue(Selection selection, string field, string value) =>
        Edit("setValue", selection, new { field, value });

    public Selection SetCustom(Selection selection, string field, string value) =>
        Edit("setCustom", selection, new { field, value });

    public Selection ToggleOption(Selection selection, string field, string id) =>
        Edit("toggleOption", selection, new { field, id });

    public bool IsLocked(IEnumerable<string> locks, string field) =>
        Execute("isLocked", null, new { locks, field }).GetProperty("locked").GetBoolean();

    public bool IsGlobal(string field) =>
        Execute("isGlobal", null, new { field }).GetProperty("global").GetBoolean();

    public string[] EditorLocks(IEnumerable<string> locks) =>
        Strings(Execute("editorLocks", null, new { locks }).GetProperty("locks"));

    public string[] RestoreLocks(JsonElement locks) =>
        Strings(Execute("restoreLocks", null, new { locks }).GetProperty("locks"));

    public void MergeEditorLocks(HashSet<string> locks, HashSet<string> editor)
    {
        var result = Execute("mergeEditorLocks", null, new { locks, editor });
        var removed = Strings(result.GetProperty("remove"));
        var added = Strings(result.GetProperty("add"));
        locks.ExceptWith(removed);
        locks.UnionWith(added);
    }

    public void ToggleLock(HashSet<string> locks, string field)
    {
        var next = Strings(Execute("toggleLock", null, new { locks, field }).GetProperty("locks"));
        locks.IntersectWith(next);
        locks.UnionWith(next);
    }

    public void AddLocks(HashSet<string> locks, IEnumerable<string> fields) =>
        locks.UnionWith(Strings(Execute("addLocks", null, new { locks, fields }).GetProperty("locks")));

    public (string[] Fields, bool MorePasses) RollFields(IEnumerable<string> reached, IEnumerable<string> locks,
        IEnumerable<string> touched, int pass)
    {
        var result = Execute("rollFields", null, new { reached, locks, touched, pass });
        return (Strings(result.GetProperty("fields")), result.GetProperty("morePasses").GetBoolean());
    }

    public Selection? Roll(Selection selection, string field, IEnumerable<string> locks, Random random,
        bool transient = false, Action<Selection, Random>? rollOutfit = null)
    {
        var input = Pack(selection);
        var plan = Execute("rollPlan", input, new { field, locks, transient });
        if (plan.TryGetProperty("skipped", out _)) return null;
        if (plan.TryGetProperty("outfit", out _))
        {
            var rolled = selection.Clone();
            (rollOutfit ?? throw new InvalidOperationException("No Studio outfit roll handler."))(rolled, random);
            return rolled;
        }
        return ReadResult(Execute("roll", input, new { field, locks, transient, draws = Draw(plan, random) }));
    }

    public Selection RollPose(Selection selection, IEnumerable<string> locks, Random random)
    {
        var input = Pack(selection);
        var plan = Execute("rollPosePlan", input, new { locks });
        return ReadResult(Execute("rollPose", input, new { locks, draws = Draw(plan, random) }));
    }

    private bool ApplyNormalized(string field, JsonElement raw, Selection into)
    {
        var result = Execute("normalize", Pack(into), new { field, raw });
        if (!result.GetProperty("accepted").GetBoolean()) return false;
        var selection = ReadResult(result);
        foreach (var (key, value) in selection.Values) into.Values[key] = value;
        foreach (var (key, value) in selection.Lists)
            if (key == field) into.Lists[key] = value;
        return true;
    }

    private static int[] Draw(JsonElement plan, Random random) =>
        plan.GetProperty("drawBounds").EnumerateArray()
            .Select(bound => bound.ValueKind == JsonValueKind.Null ? random.Next() : random.Next(bound.GetInt32())).ToArray();

    private static object[]? LegacyRows(JsonElement input, string property) =>
        input.ValueKind == JsonValueKind.Object && input.TryGetProperty(property, out var rows) &&
        rows.ValueKind == JsonValueKind.Object
            ? rows.EnumerateObject().Select(row => (object)new { key = row.Name, value = LegacyValue(row.Value) }).ToArray()
            : null;

    private static object? LegacyValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Array => value.EnumerateArray()
            .Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() : null).ToArray(),
        _ => null
    };

    private static object Pack(Selection selection) =>
        new { prefabId = selection.PrefabId, values = selection.Values, lists = selection.Lists, custom = selection.Custom };

    private static Selection ReadResult(JsonElement result)
    {
        var row = result.GetProperty("selection");
        return new Selection
        {
            PrefabId = row.GetProperty("prefabId").GetString()!,
            Values = ReadMap(row.GetProperty("values"), value => value.GetString()!),
            Lists = ReadMap(row.GetProperty("lists"), value => Strings(value).ToList()),
            Custom = ReadMap(row.GetProperty("custom"), value => value.GetString()!)
        };
    }

    private static Dictionary<string, T> ReadMap<T>(JsonElement element, Func<JsonElement, T> read) =>
        element.EnumerateObject().ToDictionary(row => row.Name, row => read(row.Value), StringComparer.Ordinal);

    private static string[] Strings(JsonElement array) =>
        array.EnumerateArray().Select(item => item.GetString()!).ToArray();

    private Selection Edit(string operation, object? input, object request) =>
        ReadResult(Execute(operation, input is Selection selection ? Pack(selection) : input, request));

    private JsonElement Execute(string operation, object? input, object request)
    {
        var options = JsonSerializer.SerializeToNode(request)!.AsObject();
        options["operation"] = operation;
        if (outfitModel is not null) options["model"] = outfitModel;
        return transport.Execute("studioSelection", JsonSerializer.SerializeToElement(input), JsonSerializer.SerializeToElement(options));
    }

    public sealed record AppearanceWrite(string Field, string Value, string? Custom);
}
