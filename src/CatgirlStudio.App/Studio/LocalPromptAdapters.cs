using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CatgirlStudio.Core;

namespace CatgirlStudio.App.Studio;

/// <summary>
/// Prompt adapters for the local ComfyUI checkpoints, one per model family in
/// data/prompt-tags.json. They work from the prompt's fields rather than from the joined
/// prose, and they keep every choice: a phrase is reworded or moved to the negative channel,
/// never dropped, except the instructions meant only for the cloud provider. Each group of
/// fields is packed into its own CLIP windows at phrase boundaries, so a 75-token window
/// never cuts a phrase and never mixes the subject with the setting.
/// </summary>
internal static partial class LocalPromptAdapters
{
    internal sealed record Family(string Key, bool Tags, string Quality, string Negative);

    // what one source text became
    sealed class Sink
    {
        public readonly List<string> Positive = [], Negative = [], Dropped = [];
    }

    static readonly Lazy<JsonElement> Table = new(() =>
    {
        using var stream = typeof(LocalPromptAdapters).Assembly.GetManifestResourceStream("CatgirlStudio.prompt-tags.json")
            ?? throw new InvalidOperationException("The prompt-tags.json resource is missing.");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    });

    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";

    internal static Family FamilyOf(string key) =>
        Table.Value.GetProperty("families").TryGetProperty(key, out var f)
            ? new(key, Str(f, "format") == "tags", Str(f, "quality"), Str(f, "negative"))
            : new(key, false, "", "blurry, low quality, deformed, watermark");

    internal static AdaptedPrompt Adapt(string key, PromptAdapterInput input)
    {
        var family = FamilyOf(key);
        if (input.ManualText is { } manual) return Manual(family, manual);
        if (input.Fields is { Count: > 0 } fields && input.ParticipantCount <= 1) return FromFields(family, fields);
        return FromText(family, input.EffectiveText, input.ParticipantCount);
    }

    /* ------------------------------------------------------------ hand edits */

    // A hand edit keeps the user's text and weights. Only a parenthesized "a:b" that is not a
    // weight from 0 to 2 ("16:9") is escaped, since ComfyUI would read it as a huge weight.
    static AdaptedPrompt Manual(Family family, string manual)
    {
        var positive = Join(", ", family.Quality, EscapeFalseWeights(manual.Trim()));
        var negative = NegativeOf(family, [], single: false);
        var trace = new JsonObject { ["adapter"] = "manual", ["family"] = family.Key };
        return new(positive, negative, [positive], trace);
    }

    [GeneratedRegex(@"\(([^()]*):([^()]*)\)")] private static partial Regex WeightLike();

    internal static string EscapeFalseWeights(string text) => WeightLike().Replace(text, m =>
        double.TryParse(m.Groups[2].Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var w) && w > 0 && w <= 2
            ? m.Value
            : @"\(" + m.Groups[1].Value + ":" + m.Groups[2].Value + @"\)");

    /* ------------------------------------------------------- structured fields */

    static AdaptedPrompt FromFields(Family family, IReadOnlyList<PromptField> fields)
    {
        var groups = GroupNames();
        var units = groups.ToDictionary(g => g, _ => new List<string>());
        var negatives = new List<string>();
        var records = new JsonArray();
        foreach (var field in fields)
        {
            var group = GroupOf(field.Key);
            if (family.Tags) Leaves(field, field.Key, family, units[group], negatives, records);
            else
            {
                var sink = Phrases(field.Text, family);
                units[group].AddRange(sink.Positive.Select(sentence => sentence + "."));
                negatives.AddRange(sink.Negative);
                records.Add(Record(field.Key, field.Text, sink));
            }
        }
        // the first window carries the quality and subject, so SDXL's pooled embedding describes her
        var lead = Join(", ", family.Quality, family.Tags ? SubjectTags(Cat(fields), 1) : "");
        var parts = new List<string>();
        foreach (var group in groups)
            parts.AddRange(Pack(units[group], family.Tags ? ", " : " ", parts.Count == 0 ? lead : ""));
        var trace = new JsonObject
        {
            ["adapter"] = family.Tags ? "tags" : "prose", ["family"] = family.Key, ["fields"] = records,
            ["chunks"] = new JsonArray(parts.Select(p => (JsonNode)p).ToArray())
        };
        return new(string.Join(family.Tags ? ", " : " ", parts), NegativeOf(family, negatives, single: true), parts, trace);
    }

    // Tag families write each part of a block in its own form ("cherry pink hair").
    static void Leaves(PromptField field, string path, Family family, List<string> into, List<string> negatives, JsonArray records)
    {
        if (field.Parts.Count > 0)
        {
            foreach (var part in field.Parts) Leaves(part, path + "." + part.Key, family, into, negatives, records);
            return;
        }
        var text = OptionTags(field, family.Key) ?? Template(field.Key, field.Text);
        var sink = Phrases(text, family);
        if (sink.Positive.Count > 0) into.Add(string.Join(", ", sink.Positive));
        negatives.AddRange(sink.Negative);
        records.Add(Record(path, field.Text, sink));
    }

    static string? OptionTags(PromptField field, string family)
    {
        if (field.OptionId is null || !Table.Value.GetProperty("options").TryGetProperty(field.Key, out var byOption) ||
            !byOption.TryGetProperty(field.OptionId, out var tags)) return null;
        return tags.TryGetProperty(family, out var own) ? own.GetString() : tags.TryGetProperty("tags", out var any) ? any.GetString() : null;
    }

    static string Template(string key, string text) =>
        Table.Value.GetProperty("fields").TryGetProperty(key, out var t) ? t.GetString()!.Replace("{text}", text) : text;

    static bool Cat(IEnumerable<PromptField> fields) =>
        fields.Any(f => f.Key == "species" ? f.Text.Contains("cat", StringComparison.OrdinalIgnoreCase) : Cat(f.Parts));

    static string SubjectTags(bool cat, int count)
    {
        var tags = Table.Value.GetProperty("subjectTags");
        return count >= 2 ? Str(tags, "pair") : Join(", ", Str(tags, "single"), cat ? Str(tags, "cat") : "");
    }

    static List<string> GroupNames() => Table.Value.GetProperty("groups").EnumerateObject().Select(g => g.Name).ToList();

    // a field outside every group still goes in: with the setting, nothing is lost
    static string GroupOf(string key) =>
        Table.Value.GetProperty("groups").EnumerateObject()
            .FirstOrDefault(g => g.Value.EnumerateArray().Any(k => k.GetString() == key)).Name ?? "setting";

    /* ------------------------------------------------------ composed text */

    // Scenes arrive as composed text with "Label: value" lines; each paragraph is its own chunk.
    static AdaptedPrompt FromText(Family family, string text, int count)
    {
        var parts = new List<string>();
        var negatives = new List<string>();
        var records = new JsonArray();
        var lead = Join(", ", family.Quality,
            family.Tags ? SubjectTags(text.Contains("cat-girl", StringComparison.OrdinalIgnoreCase), count) : "");
        foreach (var paragraph in text.Replace("\r", "").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var units = new List<string>();
            foreach (var raw in paragraph.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (raw is "Scene" || raw.StartsWith("Participant ", StringComparison.Ordinal) && raw.Length <= 14) continue;
                var line = LineLabel().Replace(raw, "");
                var sink = Phrases(family.Tags ? Unscaffold(line) : line, family);
                if (family.Tags) { if (sink.Positive.Count > 0) units.Add(string.Join(", ", sink.Positive)); }
                else units.AddRange(sink.Positive.Select(sentence => sentence + "."));
                negatives.AddRange(sink.Negative);
                records.Add(Record("text", raw, sink));
            }
            parts.AddRange(Pack(units, family.Tags ? ", " : " ", parts.Count == 0 ? lead : ""));
        }
        var trace = new JsonObject
        {
            ["adapter"] = "text", ["family"] = family.Key, ["fields"] = records,
            ["chunks"] = new JsonArray(parts.Select(p => (JsonNode)p).ToArray())
        };
        return new(string.Join(family.Tags ? ", " : " ", parts), NegativeOf(family, negatives, single: count <= 1), parts, trace);
    }

    [GeneratedRegex(@"^(?:Camera|Pose|Background|Expression|Style|Palette|Mood|Focus|Action|Lighting|Color|Frame|Format):\s*")]
    private static partial Regex LineLabel();

    /* ------------------------------------------------------------- phrases */

    [GeneratedRegex(@"(?<=[.!?])\s+")] private static partial Regex SentenceBreak();
    [GeneratedRegex(@"\s*[,;:]\s*")] private static partial Regex ClauseBreak();
    [GeneratedRegex(@"^(?:but\s+)?(?:no|not|never|without|avoid|avoiding)\s+", RegexOptions.IgnoreCase)] private static partial Regex Negation();
    [GeneratedRegex(@"^Create an?\s+", RegexOptions.IgnoreCase)] private static partial Regex CreateLead();
    [GeneratedRegex(@",?\s*\b\d{3,4}x\d{3,4}\b")] private static partial Regex Dimensions();
    [GeneratedRegex(@"\(\s*\d+:\d+\s*([^()]*)\)")] private static partial Regex Ratio();
    [GeneratedRegex(@"^(?:She|Her look|The mood)\s+(?:is|has|wears|are)\s+")] private static partial Regex Scaffold();
    [GeneratedRegex(@"\s*\(([^():]+)\)")] private static partial Regex Aside();

    static string Unscaffold(string text) => Scaffold().Replace(text, "");

    /// <summary>
    /// Splits a text into sentences and clauses. A clause led by a negation goes to the negative
    /// channel without the negating word; a cloud-only instruction is dropped and reported; every
    /// other clause stays, in order, with parentheses escaped so ComfyUI never reads a weight.
    /// </summary>
    static Sink Phrases(string text, Family family)
    {
        var sink = new Sink();
        var transport = Table.Value.GetProperty("common").GetProperty("transport").EnumerateArray().Select(t => t.GetString()!).ToList();
        foreach (var raw in SentenceBreak().Split(text.Trim()))
        {
            var sentence = raw.Trim().TrimEnd('.', ' ');
            if (sentence.Length == 0) continue;
            if (transport.Any(t => sentence.Contains(t, StringComparison.OrdinalIgnoreCase))) { sink.Dropped.Add(sentence); continue; }
            sentence = Rewrite(Ratio().Replace(Dimensions().Replace(CreateLead().Replace(sentence, ""), ""), " $1"));
            // a tag model reads an aside such as "(tareme)" best as a tag of its own
            if (family.Tags) sentence = Aside().Replace(Unscaffold(sentence), ", $1");
            var kept = new List<string>();
            foreach (var clause in ClauseBreak().Split(sentence).Select(c => c.Trim()).Where(c => c.Length > 0))
            {
                if (Negation().Match(clause) is { Success: true } negation) sink.Negative.Add(Escape(clause[negation.Length..]));
                else kept.Add(Escape(clause));
            }
            if (kept.Count > 0) sink.Positive.Add(string.Join(", ", kept));
        }
        return sink;
    }

    static string Rewrite(string text)
    {
        foreach (var rule in Table.Value.GetProperty("common").GetProperty("rewrites").EnumerateArray())
            text = Regex.Replace(text, Str(rule, "pattern"), Str(rule, "replacement"));
        return text;
    }

    internal static string Escape(string text) => text.Replace("(", @"\(").Replace(")", @"\)");

    /* ---------------------------------------------------------- CLIP windows */

    // CLIP reads 75 tokens per window and ComfyUI cuts a longer text wherever it ends, even in
    // the middle of a phrase. The estimate counts a word as one token per seven letters and a
    // digit or symbol as one; on the catalog's English text it runs about 4% above the real
    // count and at worst 20% below it, so 66 keeps a window under 75.
    internal const int WindowTokens = 66;

    [GeneratedRegex(@"[A-Za-z]+|\d|[^\sA-Za-z\d\\]")] private static partial Regex TokenLike();

    internal static int Tokens(string text) =>
        TokenLike().Matches(text).Sum(m => char.IsLetter(m.Value[0]) ? 1 + (m.Value.Length - 1) / 7 : 1);

    /// <summary>
    /// Packs units (a tag leaf, a sentence) into windows in order. A unit is split only when it
    /// alone is longer than a window, and then only at its commas; the lead opens the first window.
    /// </summary>
    static List<string> Pack(IEnumerable<string> units, string separator, string lead)
    {
        var windows = new List<string>();
        var current = lead;
        void Add(string piece, string glue)
        {
            var joined = current.Length == 0 ? piece : current + glue + piece;
            if (current.Length > 0 && Tokens(joined) > WindowTokens)
            {
                windows.Add(current);
                joined = piece;
            }
            current = joined;
        }
        foreach (var unit in units.Where(u => u.Length > 0))
        {
            var clauses = unit.Split(", ");
            if (Tokens(unit) <= WindowTokens || clauses.Length == 1)
            {
                Add(unit, separator);
                continue;
            }
            Add(clauses[0], separator);
            foreach (var clause in clauses.Skip(1)) Add(clause, ", ");
        }
        if (current.Length > 0) windows.Add(current);
        return windows;
    }

    static string NegativeOf(Family family, IEnumerable<string> moved, bool single)
    {
        var common = Table.Value.GetProperty("common");
        var items = new List<string> { Str(common, "negative") };
        if (single) items.Add(Str(common, "singleNegative"));
        items.Add(family.Negative);
        items.AddRange(moved);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return string.Join(", ", items.SelectMany(i => i.Split(',')).Select(i => i.Trim()).Where(i => i.Length > 0 && seen.Add(i)));
    }

    static JsonObject Record(string key, string source, Sink sink) => new()
    {
        ["key"] = key, ["source"] = source,
        ["positive"] = new JsonArray(sink.Positive.Select(p => (JsonNode)p).ToArray()),
        ["negative"] = new JsonArray(sink.Negative.Select(p => (JsonNode)p).ToArray()),
        ["dropped"] = new JsonArray(sink.Dropped.Select(p => (JsonNode)p).ToArray())
    };

    static string Join(string separator, params string[] parts) => string.Join(separator, parts.Where(p => p.Length > 0));
}
