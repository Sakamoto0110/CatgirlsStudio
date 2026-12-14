using System.Text.Json;
using System.Text.Json.Nodes;

namespace CatgirlsStudio.Core;

public sealed record WeightedSceneRoll(JsonElement Result, SceneDraft? Draft, string? SelectedId);

/// <summary>Runs the native weighted operations and applies a selected candidate to a Studio draft.</summary>
public sealed class StudioWeightedSelection(IStudioGraphTransport transport, Func<JsonElement> readDimensions,
    string catalogRef, string sdkId)
{
    public const string ReceiptKey = "weightedSelection";
    private const string SceneOwner = "$scene";
    private readonly Lazy<Dictionary<string, Dimension>> dimensions = new(() => ReadDimensions(readDimensions()));

    public JsonElement Rank(JsonElement draft, JsonElement request) => Execute("weightedRank", draft, request);
    public JsonElement Sample(JsonElement draft, JsonElement request) => Execute("weightedSample", draft, request);

    public JsonElement Rank(SceneComposer composer, SceneDraft draft, JsonElement request) =>
        Rank(Prepare(composer, draft).Input, request);

    public WeightedSceneRoll Roll(SceneComposer composer, SceneDraft draft, JsonElement request, string temperature, ulong seed)
    {
        var (next, input) = Prepare(composer, draft);
        var sampleRequest = SamplingRequest(request, temperature, [seed]);
        var result = Sample(input, sampleRequest);
        if (result.GetProperty("status").GetString() != "SAT" || !result.GetProperty("complete").GetBoolean())
            return new(result, null, null);

        var draw = result.GetProperty("sampling").GetProperty("draws").EnumerateArray().Single();
        var id = draw.GetProperty("id").GetString()!;
        if (draw.GetProperty("seed").GetUInt64() != seed ||
            result.GetProperty("sampling").GetProperty("mode").GetString() != temperature)
            throw new InvalidDataException("The weighted draw does not match the requested seed and temperature.");
        var candidate = result.GetProperty("candidates").EnumerateArray().Single(row => row.GetProperty("id").GetString() == id);
        if (candidate.GetProperty("status").GetString() != "eligible")
            throw new InvalidDataException("The weighted draw returned an ineligible candidate.");

        foreach (var assignment in candidate.GetProperty("assignments").EnumerateArray())
            Apply(composer.Catalog, next, assignment);
        if (!composer.Build(next).Valid)
            throw new InvalidDataException("The selected alternative could not be composed as a Studio scene.");

        (next.Extensions ??= new(StringComparer.Ordinal))[ReceiptKey] = JsonSerializer.SerializeToElement(new
        {
            schemaVersion = "catgirl.studio-weighted-replay/1",
            catalogRef, sdkId, preferenceRevision = result.GetProperty("preferenceRevision"),
            seed, temperature, selectedId = id, draft = input, request = sampleRequest
        }, SceneDraft.Json);
        return new(result, next, id);
    }

    public static JsonElement SamplingRequest(JsonElement request, string temperature, ulong[] seeds)
    {
        if (JsonNode.Parse(request.GetRawText()) is not JsonObject options)
            throw new JsonException("A weighted selection request object is required.");
        options["temperature"] = temperature;
        options["seeds"] = JsonSerializer.SerializeToNode(seeds);
        return JsonSerializer.SerializeToElement(options);
    }

    private JsonElement Execute(string operation, JsonElement draft, JsonElement request)
    {
        var result = transport.Execute(operation, draft, request);
        var revision = request.TryGetProperty("preferenceRevision", out var expected) ? expected.GetString() : null;
        if (result.GetProperty("schemaVersion").GetString() != "catgirl.scene-weighted-selection/1" ||
            result.GetProperty("catalogRef").GetString() != catalogRef ||
            result.GetProperty("preferenceRevision").GetString() != revision)
            throw new InvalidDataException("The weighted selection result has an unexpected schema, catalog or revision.");
        return result;
    }

    private static (SceneDraft Draft, JsonElement Input) Prepare(SceneComposer composer, SceneDraft draft)
    {
        if (draft.Legacy?.Compatibility == true)
            throw new InvalidOperationException("Weighted selection requires an independent scene.");
        var next = draft.Clone();
        next.Extensions?.Remove(ReceiptKey);
        var input = next.Clone();
        var referenced = input.ActiveCharacterIds.Select(id => input.Characters[id])
            .Where(actor => actor.References is { ValueKind: JsonValueKind.Array } assets && assets.GetArrayLength() > 0)
            .ToArray();
        if (referenced.Length > 0)
        {
            var locks = StudioNpcBridge.For(composer.Selections.Engine.Catalog).IdentityLocks();
            foreach (var actor in referenced) actor.Locks.UnionWith(locks);
        }
        return (next, JsonSerializer.SerializeToElement(input, SceneDraft.Json));
    }

    private void Apply(SceneCatalog catalog, SceneDraft next, JsonElement assignment)
    {
        var owner = assignment.GetProperty("owner").GetString()!;
        var canonical = assignment.GetProperty("value").GetString();
        var axis = dimensions.Value[assignment.GetProperty("axis").GetString()!];
        var value = canonical is null ? null : axis.Choices[canonical];

        if (axis.Name.StartsWith("catalog.", StringComparison.Ordinal) && value is not null)
        {
            var name = axis.Name["catalog.".Length..];
            var scope = owner == SceneOwner ? "scene" : "character";
            if (catalog.FieldScopes.GetValueOrDefault(name) != scope || SceneSelections.IsOutfit(name))
                throw new InvalidDataException("The weighted assignment is outside the Studio field scope.");
            var attributes = owner == SceneOwner ? next.Scene.Attributes : Actor(next, owner).Attributes;
            if (attributes.GetValueOrDefault(name) is not { ValueKind: JsonValueKind.String } current ||
                current.GetString() != canonical)
                attributes[name] = JsonSerializer.SerializeToElement(value);
            return;
        }

        var actor = Actor(next, owner);
        switch (axis.Name)
        {
            case "prefabs.selection" when value is not null:
                if (actor.Pose?.PrefabId != canonical) actor.Pose = new(value);
                break;
            case "scene.action":
                if (value is not null) actor.Action ??= new();
                if (actor.Action is { } action && (canonical is null || action.ActionId != canonical)) action.ActionId = value;
                break;
            case "scene.action2":
                if (value is not null) actor.Action ??= new();
                if (actor.Action is { } complement && (canonical is null || complement.Action2Id != canonical)) complement.Action2Id = value;
                break;
            default:
                throw new InvalidDataException("The weighted assignment has no Studio draft field.");
        }
    }

    private static CharacterDraft Actor(SceneDraft draft, string id) =>
        draft.ActiveCharacterIds.Contains(id) ? draft.Characters[id] :
            throw new InvalidDataException("The weighted assignment refers to an inactive Studio character.");

    private sealed record Dimension(string Name, Dictionary<string, string> Choices);

    private static Dictionary<string, Dimension> ReadDimensions(JsonElement graph) =>
        graph.EnumerateArray().Where(axis => !axis.GetProperty("multiple").GetBoolean()).ToDictionary(
            axis => axis.GetProperty("vertex").GetString()!,
            axis => new Dimension(axis.GetProperty("name").GetString()!,
                axis.GetProperty("choices").EnumerateArray().ToDictionary(choice => choice.GetProperty("vertex").GetString()!,
                    choice => choice.GetProperty("sourceId").GetString()!, StringComparer.Ordinal)),
            StringComparer.Ordinal);
}
