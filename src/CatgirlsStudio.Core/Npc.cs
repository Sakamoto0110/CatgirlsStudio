using System.Text.Json;
using System.Text.Json.Nodes;

namespace CatgirlsStudio.Core;

/// <summary>What changed in a variant compared with the NPC's reference portrait.</summary>
[Flags]
public enum Drift
{
    None = 0,
    Face = 1,
    Silhouette = 2,
    Proportions = 4
}

public enum Review
{
    /// <summary>Not looked at yet.</summary>
    Pending,
    /// <summary>The same character as the reference: part of the set.</summary>
    Approved,
    /// <summary>Marked as drifting from the reference (see <see cref="NpcImage.Flags"/>).</summary>
    Drifted
}

/// <summary>An image in an NPC's set: what it varies, how it was made and how it was reviewed.</summary>
public sealed class NpcImage
{
    public const string New = "new", Edit = "edit", Reference = "reference";

    public required string ImageId { get; init; }
    /// <summary>"portrait", "expression", "outfit" or "pose".</summary>
    public required string Axis { get; init; }
    /// <summary>The expression, ready outfit or pose it shows (the framing, for a portrait).</summary>
    public required string OptionId { get; init; }
    public required string Label { get; init; }
    /// <summary><see cref="New"/> (a prompt of its own), <see cref="Edit"/> (a targeted edit of the
    /// reference) or <see cref="Reference"/> (a new scene with the reference attached).</summary>
    public required string Method { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
    public Review Review { get; set; }
    public Drift Flags { get; set; }
    /// <summary>What the app's silhouette check noticed; null when it could not check.</summary>
    public Drift? Suggested { get; set; }
    /// <summary>How much the silhouettes overlap (0..1), when checked.</summary>
    public double? Overlap { get; set; }

    public JsonObject ToJson() => new()
    {
        ["image"] = ImageId,
        ["axis"] = Axis,
        ["option"] = OptionId,
        ["label"] = Label,
        ["method"] = Method,
        ["at"] = At.ToString("o"),
        ["review"] = Review.ToString().ToLowerInvariant(),
        ["flags"] = Flags == Drift.None ? null : Names(Flags),
        ["suggested"] = Suggested is { } s ? Names(s) : null,
        ["overlap"] = Overlap is { } o ? Math.Round(o, 3) : null
    };

    public static NpcImage? FromJson(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || Str(e, "image") is not { } image) return null;
        return new NpcImage
        {
            ImageId = image,
            Axis = Str(e, "axis") ?? "portrait",
            OptionId = Str(e, "option") ?? "",
            Label = Str(e, "label") ?? "",
            Method = Str(e, "method") ?? New,
            At = Date(e, "at") ?? DateTimeOffset.Now,
            Review = Enum.TryParse<Review>(Str(e, "review"), true, out var r) ? r : Review.Pending,
            Flags = ParseDrift(e, "flags") ?? Drift.None,
            Suggested = ParseDrift(e, "suggested"),
            Overlap = e.TryGetProperty("overlap", out var o) && o.ValueKind == JsonValueKind.Number && o.TryGetDouble(out var d) ? d : null
        };
    }

    internal static DateTimeOffset? Date(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && v.TryGetDateTimeOffset(out var d) ? d : null;

    static JsonArray Names(Drift d) =>
        new(Enum.GetValues<Drift>().Where(f => f != Drift.None && d.HasFlag(f)).Select(f => (JsonNode)JsonValue.Create(f.ToString().ToLowerInvariant())).ToArray());

    static Drift? ParseDrift(JsonElement e, string key)
    {
        if (!e.TryGetProperty(key, out var a) || a.ValueKind != JsonValueKind.Array) return null;
        var d = Drift.None;
        foreach (var n in a.EnumerateArray())
            if (n.ValueKind == JsonValueKind.String && Enum.TryParse<Drift>(n.GetString(), true, out var f)) d |= f;
        return d;
    }

    internal static string? Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>
/// A reusable character: her name, role and personality, the look she was saved with (its
/// identity fields are who she is, the rest is how she usually appears), the reference
/// portrait her variants start from, and her set of images.
/// </summary>
public sealed class Npc
{
    public required string Id { get; init; }
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string Personality { get; set; } = "";
    /// <summary>The fields she was saved from: species, face, hair and body (the identity
    /// fields), plus her usual outfit and setting.</summary>
    public Selection Look { get; set; } = new();
    /// <summary>The image every variant starts from, or null before there is one.</summary>
    public string? ReferenceId { get; set; }
    public List<NpcImage> Images { get; init; } = [];
    public DateTimeOffset Created { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.Now;
    /// <summary>When the set was last accepted (no image left to review), or null.</summary>
    public DateTimeOffset? Accepted { get; set; }

    public int Count(Review r) => Images.Count(i => i.Review == r);

    public JsonObject ToJson() => new()
    {
        ["id"] = Id,
        ["name"] = Name,
        ["role"] = Role,
        ["personality"] = Personality,
        ["look"] = Look.ToJson(),
        ["reference"] = ReferenceId,
        ["images"] = new JsonArray(Images.Select(i => (JsonNode)i.ToJson()).ToArray()),
        ["created"] = Created.ToString("o"),
        ["updated"] = Updated.ToString("o"),
        ["accepted"] = Accepted?.ToString("o")
    };

    public static Npc? FromJson(JsonElement e, PromptEngine engine)
    {
        if (e.ValueKind != JsonValueKind.Object || NpcImage.Str(e, "id") is not { } id) return null;
        DateTimeOffset? Date(string key) => NpcImage.Date(e, key);
        var npc = new Npc
        {
            Id = id,
            Name = NpcImage.Str(e, "name") ?? "",
            Role = NpcImage.Str(e, "role") ?? "",
            Personality = NpcImage.Str(e, "personality") ?? "",
            ReferenceId = NpcImage.Str(e, "reference"),
            Created = Date("created") ?? DateTimeOffset.Now,
            Updated = Date("updated") ?? DateTimeOffset.Now,
            Accepted = Date("accepted")
        };
        e.TryGetProperty("look", out var look);
        npc.Look = StudioNpcBridge.For(engine.Catalog).RestoreLook(look);
        if (e.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array)
            foreach (var i in images.EnumerateArray())
                if (NpcImage.FromJson(i) is { } img) npc.Images.Add(img);
        return npc;
    }
}

/// <summary>The character side of a selection: which fields say who she is, and the setups an
/// NPC's set is made from. Every setup keeps the identity fields of the look it starts from.</summary>
public static class Character
{
    /// <summary>Values that say "nothing chosen" (they add nothing to the prompt).</summary>
    static readonly HashSet<string> Unset = ["notset", "none"];

    /// <summary>Writes the identity fields of <paramref name="from"/> over <paramref name="into"/>.</summary>
    public static void CopyIdentity(Catalog catalog, Selection from, Selection into) =>
        StudioNpcBridge.For(catalog).CopyIdentity(from, into);

    /// <summary>The identity fields that differ between two selections.</summary>
    public static IReadOnlyList<VarDef> IdentityChanges(Catalog catalog, Selection a, Selection b) =>
        StudioNpcBridge.For(catalog).IdentityChanges(a, b).Select(key => catalog.Vars[key]).ToArray();

    /// <summary>Who she is in a few words: each identity field the prompt reaches and sets,
    /// as (field label, chosen option).</summary>
    public static IReadOnlyList<(string Label, string Value)> Describe(PromptEngine engine, Selection s)
    {
        var used = engine.Build(s).Used;
        var list = new List<(string, string)>();
        foreach (var v in engine.Catalog.IdentityVars.Where(v => used.Contains(v.Key) && !v.Multi))
        {
            var value = s.Values.GetValueOrDefault(v.Key) ?? v.Default;
            if (value is null || Unset.Contains(value)) continue;
            var text = value == PromptEngine.Custom ? s.Custom.GetValueOrDefault(v.Key)?.Trim()
                : ColorWords.IsHex(value) ? value
                : v.Find(value)?.Pt;
            if (!string.IsNullOrEmpty(text)) list.Add((v.Label, text));
        }
        return list;
    }

    /// <summary>The setup with another pose, as an NPC takes it: the pose's suggestions
    /// (camera, expression, background...) apply, but never to who she is or what she wears.</summary>
    public static Selection WithPose(PromptEngine engine, Selection look, string prefabId) =>
        StudioNpcBridge.For(engine.Catalog).WithPose(look, prefabId);

    /// <summary>The neutral reference portrait: standing, facing the viewer with a calm face,
    /// on a transparent background, in her usual outfit. <paramref name="camera"/> is the framing.</summary>
    public static Selection Portrait(PromptEngine engine, Selection look, string camera) =>
        StudioNpcBridge.For(engine.Catalog).Portrait(look, camera);

    /// <summary>The setup with one value changed: an expression, or a ready outfit.</summary>
    public static Selection With(PromptEngine engine, Selection selection, string axis, string id) =>
        StudioNpcBridge.For(engine.Catalog).WithValue(selection, axis, id);
}
