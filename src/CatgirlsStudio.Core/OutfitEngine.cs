using System.Text.Json;
using System.Text.RegularExpressions;

namespace CatgirlsStudio.Core;

/// <summary>Something a prompt placeholder can come from besides the catalog variables
/// ({{outfit}} comes from the <see cref="OutfitEngine"/>).</summary>
public interface IPromptProvider
{
    bool Handles(string name);
    /// <summary>Whether the placeholder is a field the user picks (shown, rolled, locked). A text the
    /// provider derives from other choices, like the outfit's modesty rule, is not.</summary>
    bool IsField(string name);
    /// <summary>Raw text; {{catalog}} placeholders in it are expanded by the prompt engine.</summary>
    string Text(string name, Selection s);
    /// <summary>The text split into parts, so a quick edit can name only the part that changed.</summary>
    IReadOnlyList<PromptPart> Parts(string name, Selection s);
    /// <summary>Takes a value (including ones saved before this provider existed).</summary>
    bool Normalize(string key, object? raw, Selection into);
    void AddDefaults(Selection s);
}

public sealed record PromptPart(string Key, string Name, string LabelPt, string Text)
{
    public string? EditInstruction { get; init; }
}

/// <summary>A customizable property of a piece (color, pattern, sleeves...).</summary>
public sealed class PropDef
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public required string Name { get; init; }
    public string? Default { get; init; }
    public required IReadOnlyList<OptionDef> Options { get; init; }
    public bool IsColor { get; init; }
}

/// <summary>A property as one piece offers it: its own default, the options it allows, or a fixed value.</summary>
public sealed class PieceProp
{
    public required PropDef Def { get; init; }
    public string? Default { get; init; }
    public IReadOnlyList<string>? Allow { get; init; }
    public string? Fixed { get; init; }

    public string Key => Def.Key;
    public IReadOnlyList<OptionDef> Options { get; internal init; } = [];
    public bool Editable { get; internal init; }
    internal bool AcceptsHex { get; init; }
}

public sealed class Piece
{
    public required string Slot { get; init; }
    public required string Id { get; init; }
    public required string Pt { get; init; }
    public required string En { get; init; }
    public string? Group { get; init; }
    /// <summary>Offered only while this Estilo (theme) is picked.</summary>
    public string? Theme { get; init; }
    /// <summary>The legs show, so the Meias slot is offered.</summary>
    public bool Legs { get; init; }
    /// <summary>Slots this piece already takes care of (a ready outfit with shoes covers feet).</summary>
    public IReadOnlySet<string> Covers { get; init; } = new HashSet<string>();
    /// <summary>At-home piece (a little midriff, thin straps): switches the modesty rule to the relaxed one.</summary>
    public bool Relaxed { get; init; }
    /// <summary>Optional key into the catalog's garment instructions.</summary>
    public string? ModestyProfile { get; init; }
    public required IReadOnlyList<PieceProp> Props { get; init; }
}

public sealed class OutfitSlot
{
    public required string Id { get; init; }
    public required string Pt { get; init; }
    public required string Name { get; init; }
    public required IReadOnlyList<Piece> Pieces { get; init; }
    public Piece? Find(string? id) => id is null ? null : Pieces.FirstOrDefault(p => p.Id == id);
}

public sealed record OutfitMode(string Id, string Pt, IReadOnlyList<string> Slots, string Main);

/// <summary>A slot as shown right now: the piece in it and the properties that piece offers.</summary>
public sealed record SlotState(OutfitSlot Slot, Piece Piece, IReadOnlyList<PieceProp> Props);

/// <summary>
/// The outfit, from data/outfits.json. Every piece declares what can be customized on it
/// (and how), the mode decides which body slots are in use, and the engine builds both the
/// fields to show and the text of {{outfit}}. Values live in the selection under
/// "outfit.mode", "outfit.&lt;slot&gt;" and "outfit.&lt;slot&gt;.&lt;prop&gt;".
/// </summary>
public sealed partial class OutfitEngine : IPromptProvider
{
    public const string Var = "outfit";
    /// <summary>{{outfitModesty}}: instructions for active garments or the legacy outfit rule.</summary>
    public const string ModestyVar = "outfitModesty";

    const string PropName = "[A-Za-z][A-Za-z0-9_]*";
    [GeneratedRegex(@"(?<!\{)\{(" + PropName + @")\}(?!\})")] private static partial Regex PropRx();
    // "a" right before a property ("a {fit} {color} blouse"): marked, then settled once the
    // properties are in, so it reads "an oversized..." or "an olive green..." when it should
    [GeneratedRegex(@"\ba (?=\{" + PropName + @"\}(?!\}))")] private static partial Regex ArticleRx();
    [GeneratedRegex("\u0001(?<gap>[\\s" + PromptEngine.EmptyMarker + "]*)(?<next>\\S)")] private static partial Regex MarkedArticleRx();
    const string ArticleMark = "\u0001";

    readonly StudioOutfitBridge bridge;
    public IReadOnlyList<OutfitMode> Modes { get; }
    public OrderedDictionary<string, OutfitSlot> Slots { get; }
    public IReadOnlyDictionary<string, PropDef> Props { get; }
    /// <summary>The legacy rules and the named, piece-specific garment instructions.</summary>
    public IReadOnlyDictionary<string, string> Modesty { get; }
    public string GraphModel => bridge.Model;

    public OutfitEngine(Catalog catalog, string outfitsJson, IStudioGraphTransport transport)
    {
        using var doc = JsonDocument.Parse(outfitsJson);
        var root = doc.RootElement;

        var props = new Dictionary<string, PropDef>();
        var lists = new Dictionary<string, string[]>();
        foreach (var p in root.GetProperty("props").EnumerateObject())
        {
            var d = p.Value;
            var list = d.TryGetProperty("list", out var l) ? l.GetString() : null;
            var property = new PropDef
            {
                Key = p.Name,
                Label = d.GetProperty("label").GetString()!,
                Name = d.GetProperty("name").GetString()!,
                Default = d.TryGetProperty("default", out var def) ? def.GetString() : null,
                Options = list is not null
                    ? catalog.Lists.GetValueOrDefault(list) ?? throw new InvalidDataException($"outfits.json: prop {p.Name} names unknown list {list}")
                    : d.GetProperty("options").EnumerateArray().Select(Catalog.ReadOption).ToList(),
                IsColor = list == "colors"
            };
            props[p.Name] = property;
            if (list is not null && !lists.ContainsKey(list)) lists.Add(list, property.Options.Select(o => o.Id).ToArray());
        }
        Props = props;

        Modes = root.GetProperty("modes").EnumerateArray().Select(m => new OutfitMode(
            m.GetProperty("id").GetString()!,
            m.GetProperty("pt").GetString()!,
            m.GetProperty("slots").EnumerateArray().Select(x => x.GetString()!).ToList(),
            m.GetProperty("main").GetString()!)).ToList();

        Modesty = root.GetProperty("modesty").EnumerateObject().ToDictionary(m => m.Name, m => m.Value.GetString()!);
        foreach (var k in new[] { "default", "relaxed" })
            if (!Modesty.ContainsKey(k)) throw new InvalidDataException($"outfits.json: modesty.{k} is missing");

        bridge = new StudioOutfitBridge(transport, outfitsJson, lists);
        Slots = [];
        foreach (var s in root.GetProperty("slots").EnumerateObject())
        {
            var properties = bridge.Pieces.GetProperty(s.Name);
            var pieces = s.Value.GetProperty("pieces").EnumerateArray().Select(p => new Piece
            {
                Slot = s.Name,
                Id = p.GetProperty("id").GetString()!,
                Pt = p.GetProperty("pt").GetString()!,
                En = p.GetProperty("en").GetString()!,
                Group = p.TryGetProperty("group", out var g) ? g.GetString() : null,
                Theme = p.TryGetProperty("theme", out var t) ? t.GetString() : null,
                Legs = p.TryGetProperty("legs", out var legs) && legs.ValueKind == JsonValueKind.True,
                Covers = p.TryGetProperty("covers", out var c) ? c.EnumerateArray().Select(x => x.GetString()!).ToHashSet() : new HashSet<string>(),
                Relaxed = p.TryGetProperty("relaxed", out var r) && r.ValueKind == JsonValueKind.True,
                ModestyProfile = ReadModestyProfile(s.Name, p),
                Props = properties.GetProperty(p.GetProperty("id").GetString()!).EnumerateArray().Select(ReadProperty).ToList()
            }).ToList();
            Slots[s.Name] = new OutfitSlot
            {
                Id = s.Name,
                Pt = s.Value.GetProperty("pt").GetString()!,
                Name = s.Value.GetProperty("name").GetString()!,
                Pieces = pieces
            };
        }
    }

    string? ReadModestyProfile(string slot, JsonElement piece)
    {
        if (!piece.TryGetProperty("modestyProfile", out var value)) return null;
        if (value.ValueKind == JsonValueKind.String && value.GetString() is { } key &&
            Modesty.TryGetValue(key, out var text) && !string.IsNullOrWhiteSpace(text)) return key;
        throw new InvalidDataException(
            $"outfits.json: {slot}/{piece.GetProperty("id").GetString()} names an unsupported modestyProfile: {value.GetRawText()}");
    }

    PieceProp ReadProperty(JsonElement property)
    {
        var definition = Props[property.GetProperty("id").GetString()!];
        return new PieceProp
        {
            Def = definition,
            Default = property.GetProperty("default").GetString(),
            Allow = property.GetProperty("allow").Deserialize<string[]>(),
            Fixed = property.GetProperty("fixed").GetString(),
            Options = property.GetProperty("options").EnumerateArray().Select(id =>
                definition.Options.First(option => option.Id == id.GetString())).ToList(),
            Editable = property.GetProperty("editable").GetBoolean(),
            AcceptsHex = property.GetProperty("acceptsHex").GetBoolean()
        };
    }

    /* ----------------------------------------------------------- reading */

    public OutfitMode Mode(Selection s)
    {
        var id = bridge.Inspect(s).GetProperty("mode").GetString();
        return Modes.First(m => m.Id == id);
    }

    public bool Offered(Piece p, Selection s) =>
        Slots.TryGetValue(p.Slot, out var slot) && ReferenceEquals(slot.Find(p.Id), p)
            ? Offered(p.Slot, s).Any(piece => piece.Id == p.Id)
            : bridge.Offered(p.Theme, s);

    /// <summary>The pieces a slot offers right now (style pieces only with their Estilo).</summary>
    public IEnumerable<Piece> Offered(string slot, Selection s)
    {
        var definition = Slots[slot];
        return Enumerate();

        IEnumerable<Piece> Enumerate()
        {
            foreach (var id in Slot(bridge.Inspect(s), slot).GetProperty("offered").EnumerateArray())
                yield return definition.Find(id.GetString())!;
        }
    }

    public Piece PieceIn(string slot, Selection s) => PieceIn(bridge.Inspect(s), slot);

    static JsonElement Slot(JsonElement view, string slot) => view.GetProperty("slots").GetProperty(slot);

    Piece PieceIn(JsonElement view, string slot) =>
        Slots[slot].Find(Slot(view, slot).GetProperty("piece").GetString())
        ?? throw new InvalidOperationException($"No offered outfit piece for slot {slot}.");

    /// <summary>The slots in use: the mode's slots, minus Meias when the legs do not show and
    /// minus anything a piece in use already covers.</summary>
    public IReadOnlyList<SlotState> State(Selection s) => State(bridge.Inspect(s));

    IReadOnlyList<SlotState> State(JsonElement view)
    {
        var list = new List<SlotState>();
        foreach (var id in view.GetProperty("active").EnumerateArray())
        {
            var slot = id.GetString()!;
            var piece = PieceIn(view, slot);
            list.Add(new SlotState(Slots[slot], piece, piece.Props));
        }
        return list;
    }

    /// <summary>A color property the piece does not narrow down also takes a picked "#RRGGBB".</summary>
    public static bool AcceptsHex(PieceProp p) => p.AcceptsHex;

    /// <summary>The value of a property: fixed, or the chosen one if the piece allows it (a picked
    /// color too), or its default.</summary>
    public string PropValue(string slot, PieceProp p, Selection s)
    {
        if (!Slots.ContainsKey(slot)) return PropertyValue(bridge.Properties(slot, [p], s), p.Key);
        var row = Slot(bridge.Inspect(s), slot);
        var piece = Slots[slot].Find(row.GetProperty("piece").GetString());
        var values = piece is not null && piece.Props.Contains(p)
            ? row.GetProperty("properties") : bridge.Properties(slot, [p], s);
        return PropertyValue(values, p.Key);
    }

    static string PropertyValue(JsonElement values, string key) =>
        values.GetProperty(key).GetString() ?? throw new ArgumentOutOfRangeException(nameof(key));

    public string PieceText(string slot, Piece piece, Selection s) => PieceText(slot, piece, s, bridge.Inspect(s));

    string PieceText(string slot, Piece piece, Selection s, JsonElement view, string? visibleTemplate = null)
    {
        var values = Slots.TryGetValue(slot, out var definition) &&
            ReferenceEquals(definition.Find(Slot(view, slot).GetProperty("piece").GetString()), piece)
            ? Slot(view, slot).GetProperty("properties") : bridge.Properties(slot, piece.Props, s);
        var template = visibleTemplate ?? piece.En;
        if (slot == "underTop" && view.GetProperty("bareTop").GetBoolean())
            template = template.Replace(" under her top", "");
        template = ArticleRx().Replace(template, ArticleMark + " ");
        var text = PropRx().Replace(template, m =>
        {
            var p = piece.Props.FirstOrDefault(x => x.Key == m.Groups[1].Value);
            if (p is null) return m.Value; // stays visible so the check notices it
            var id = PropertyValue(values, p.Key);
            if (ColorWords.IsHex(id)) return ColorWords.Phrase(id);
            var en = p.Def.Options.First(o => o.Id == id).En;
            return en.Length > 0 ? en : PromptEngine.EmptyMarker; // "with {neckwear}" + nothing -> the "with" goes too
        });
        text = MarkedArticleRx().Replace(text, m =>
            ("aeioAEIO".Contains(m.Groups["next"].Value[0]) ? "an" : "a") + m.Groups["gap"].Value + m.Groups["next"].Value);
        return text.Replace(ArticleMark, "a");
    }

    /* ---------------------------------------------------- IPromptProvider */

    public bool Handles(string name) => name is Var or ModestyVar;

    public bool IsField(string name) => name == Var;

    /// <summary>True while an at-home piece is worn (in a slot that is in use).</summary>
    public bool IsRelaxed(Selection s) => bridge.Inspect(s).GetProperty("relaxed").GetBoolean();

    // A quick edit includes a garment's own instructions with the changed piece.
    public IReadOnlyList<PromptPart> Parts(string name, Selection s)
    {
        if (name == ModestyVar) return [];
        var view = bridge.Inspect(s);
        return State(view).Select(row => new PromptPart("outfit." + row.Slot.Id, row.Slot.Name, row.Slot.Pt,
            PieceText(row.Slot.Id, row.Piece, s, view))
        {
            EditInstruction = ModestyInstruction(view.GetProperty("profiles"), row.Slot)
        }).ToList();
    }

    public string Text(string name, Selection s)
    {
        if (name == ModestyVar) return ModestyText(s);
        var items = Parts(name, s).Select(p => PromptEngine.Tidy(p.Text)).Where(t => t.Length > 0).ToList();
        return items.Count < 2 ? string.Concat(items) : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];
    }

    string ModestyText(Selection s)
    {
        var view = bridge.Inspect(s);
        var profiles = view.GetProperty("profiles");
        var instructions = view.GetProperty("active").EnumerateArray().Select(id =>
            ModestyInstruction(profiles, Slots[id.GetString()!])).OfType<string>().ToList();
        if (instructions.Count > 0) return string.Join(" ", instructions);
        return Modesty[view.GetProperty("legacyModesty").GetString()!];
    }

    string? ModestyInstruction(JsonElement profiles, OutfitSlot slot) =>
        profiles.TryGetProperty(slot.Id, out var profile)
            ? $"Apply these instructions only to the selected {slot.Name}. {Modesty[profile.GetString()!]}"
            : null;

    public void AddDefaults(Selection s) => bridge.AddDefaults(s);

    public bool Normalize(string key, object? raw, Selection into) =>
        raw is string value && bridge.Normalize(key, value, into);

    /* ------------------------------------------------------------ dice */

    /// <summary>New pieces and properties in every slot in use (the mode stays).</summary>
    public void Randomize(Selection s, Random random) => bridge.Randomize(s, random);
}
