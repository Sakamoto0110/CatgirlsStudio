using System.Runtime.CompilerServices;
using System.Text.Json;

namespace CatgirlsStudio.Core;

internal sealed class StudioOutfitBridge
{
    private const string Operation = "studioOutfit";
    private readonly IStudioGraphTransport transport;
    private readonly string[] selectionKeys;
    private readonly int rollPasses;
    private readonly string rollPoolKey;
    private readonly JsonElement defaults;
    private readonly JsonElement inspectRequest;
    private readonly JsonElement normalizeRequest;
    private readonly JsonElement offeredRequest;
    private readonly JsonElement propertiesRequest;
    private readonly JsonElement rollRequest;
    private readonly ConditionalWeakTable<Selection, CachedView> views = new();

    internal StudioOutfitBridge(IStudioGraphTransport transport, string outfitsJson,
        IReadOnlyDictionary<string, string[]> lists)
    {
        this.transport = transport;
        var description = transport.Execute(Operation, JsonSerializer.SerializeToElement(new { outfitsJson, lists }),
            JsonSerializer.SerializeToElement(new { operation = "register" }));
        if (description.TryGetProperty("diagnostic", out var diagnostic))
        {
            var slot = diagnostic.GetProperty("slot").GetString();
            var piece = diagnostic.GetProperty("piece").GetString();
            var property = diagnostic.GetProperty("property").GetString();
            throw new InvalidDataException($"outfits.json: {slot}.{piece} uses unknown prop {property}");
        }

        Model = description.GetProperty("model").GetString()!;
        Pieces = description.GetProperty("pieces");
        defaults = description.GetProperty("defaults");
        selectionKeys = description.GetProperty("selectionKeys").Deserialize<string[]>()!;
        rollPasses = description.GetProperty("rollPasses").GetInt32();
        rollPoolKey = description.GetProperty("rollPoolKey").GetString()!;
        inspectRequest = Request("inspect");
        normalizeRequest = Request("normalize");
        offeredRequest = Request("offered");
        propertiesRequest = Request("properties");
        rollRequest = Request("roll");
    }

    internal string Model { get; }
    internal JsonElement Pieces { get; }

    private JsonElement Request(string operation) => JsonSerializer.SerializeToElement(new { operation, model = Model });

    internal JsonElement Inspect(Selection selection)
    {
        var view = views.GetValue(selection, _ => new CachedView());
        lock (view)
        {
            if (view.Values is not null && selectionKeys.All(key =>
                view.Values.GetValueOrDefault(key) == selection.Values.GetValueOrDefault(key)))
                return view.Result;

            var values = Values(selection);
            var result = transport.Execute(Operation, JsonSerializer.SerializeToElement(new { values }), inspectRequest);
            view.Values = values;
            view.Result = result;
            return result;
        }
    }

    internal void AddDefaults(Selection selection)
    {
        foreach (var write in defaults.EnumerateArray())
            selection.Values.TryAdd(write.GetProperty("key").GetString()!, write.GetProperty("value").GetString()!);
    }

    internal bool Normalize(string key, string value, Selection selection)
    {
        var result = transport.Execute(Operation, JsonSerializer.SerializeToElement(new { key, value }), normalizeRequest);
        foreach (var write in result.GetProperty("writes").EnumerateArray())
            selection.Values[write.GetProperty("key").GetString()!] = write.GetProperty("value").GetString()!;
        return result.GetProperty("accepted").GetBoolean();
    }

    internal bool Offered(string? pieceTheme, Selection selection)
    {
        var theme = selection.Values.GetValueOrDefault("theme");
        return transport.Execute(Operation, JsonSerializer.SerializeToElement(new { pieceTheme, theme }), offeredRequest)
            .GetProperty("offered").GetBoolean();
    }

    internal JsonElement Properties(string slot, IReadOnlyList<PieceProp> properties, Selection selection)
    {
        var definitions = properties.Select(p => new
        {
            id = p.Key,
            options = p.Options.Select(option => option.Id),
            @default = p.Default,
            definitionDefault = p.Def.Default,
            @fixed = p.Fixed,
            acceptsHex = p.AcceptsHex
        });
        return transport.Execute(Operation, JsonSerializer.SerializeToElement(new
        {
            values = selection.Values, slot, properties = definitions
        }), propertiesRequest).GetProperty("values");
    }

    internal void Randomize(Selection selection, Random random)
    {
        for (var pass = 0; pass < rollPasses; pass++)
        {
            var pool = selection.Values.GetValueOrDefault(rollPoolKey);
            var draws = RollPlan(selection, rollRequest);
            for (var i = 0; i < draws.Length; i++)
            {
                var current = selection.Values.GetValueOrDefault(rollPoolKey);
                // Custom Random implementations can edit the selection while supplying a draw.
                // The active slots remain frozen for the pass, while the offered pool stays live.
                if (current != pool)
                {
                    var remaining = draws.Skip(i).Select(draw => draw.GetProperty("key").GetString()).ToArray();
                    draws = RollPlan(selection, JsonSerializer.SerializeToElement(new { operation = "roll", model = Model, remaining }));
                    pool = current;
                    i = 0;
                }
                Draw(draws[i], selection, random);
            }
        }
    }

    private JsonElement[] RollPlan(Selection selection, JsonElement request)
    {
        var values = Values(selection);
        return transport.Execute(Operation, JsonSerializer.SerializeToElement(new { values }), request)
            .GetProperty("draws").EnumerateArray().ToArray();
    }

    private Dictionary<string, string> Values(Selection selection)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in selectionKeys)
            if (selection.Values.TryGetValue(key, out var value)) values.Add(key, value);
        return values;
    }

    private static void Draw(JsonElement draw, Selection selection, Random random)
    {
        var options = draw.GetProperty("options");
        var chosen = options[random.Next(options.GetArrayLength())];
        selection.Values[draw.GetProperty("key").GetString()!] = chosen.GetProperty("value").GetString()!;
        if (chosen.TryGetProperty("draws", out var next))
            foreach (var child in next.EnumerateArray()) Draw(child, selection, random);
    }

    private sealed class CachedView
    {
        internal Dictionary<string, string>? Values { get; set; }
        internal JsonElement Result { get; set; }
    }
}
