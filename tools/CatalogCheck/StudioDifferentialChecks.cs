using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CatgirlsStudio.Core;

internal static class StudioDifferentialChecks
{
    public static void Run(SceneComposer composer, string oracle, string? output, List<string> problems)
    {
        var inputBytes = File.ReadAllBytes(Path.Combine(oracle, "studio-cases.json"));
        using var inputs = JsonDocument.Parse(inputBytes);
        using var snapshot = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(oracle, "studio-managed.json")));
        var expected = snapshot.RootElement;
        var hash = Convert.ToHexStringLower(SHA256.HashData(inputBytes));
        if (expected.GetProperty("inputSha256").GetString() != hash ||
            expected.GetProperty("catalogRef").GetString() != composer.CatalogRef)
            throw new InvalidDataException("The frozen Studio cases and oracle have different identities.");
        var cases = expected.GetProperty("cases").EnumerateArray().ToDictionary(row => row.GetProperty("id").GetString()!);
        var json = new JsonSerializerOptions(SceneDraft.Json);
        json.Converters.Add(new JsonStringEnumConverter<SceneIssueKind>());
        var results = new List<object>();
        var outfit = (OutfitEngine)composer.Selections.Engine.Provider!;
        var failed = 0;
        foreach (var item in inputs.RootElement.GetProperty("cases").EnumerateArray())
        {
            var id = item.GetProperty("id").GetString()!;
            if (!cases.Remove(id, out var old)) throw new InvalidDataException($"Missing or repeated Studio oracle case '{id}'.");
            var expectedComposition = old.GetProperty("managed");
            var draft = SceneDraft.Parse(item.GetProperty("draft").GetRawText());
            var original = draft.Serialize();
            var differences = new List<string>();
            SceneComposition? observed = null;
            object? storedScene = null;
            JsonObject? sceneSelection = null;
            Dictionary<string, JsonElement>? characterSelections = null;
            try
            {
                var result = composer.Build(draft);
                var actual = JsonSerializer.SerializeToElement(result, json);
                foreach (var field in expectedComposition.EnumerateObject())
                {
                    if (field.Name == "sceneFields")
                    {
                        if (!result.SceneFields.SetEquals(field.Value.EnumerateArray().Select(value => value.GetString()!)))
                            differences.Add(field.Name);
                    }
                    else if (!actual.TryGetProperty(field.Name, out var value) || !Equal(value, field.Value))
                        differences.Add(field.Name);
                }
                if (original != draft.Serialize()) differences.Add("input mutation");

                var stored = SceneDraft.Parse(result.Document);
                storedScene = new
                {
                    activeIds = stored.ActiveCharacterIds,
                    characterIds = stored.Characters.Keys.ToArray(),
                    interactionIds = stored.Interactions.Select(interaction => interaction.Id).ToArray()
                };
                if (old.TryGetProperty("sceneSelection", out var expectedSelection) &&
                    expectedSelection.ValueKind != JsonValueKind.Null)
                {
                    sceneSelection = composer.Selections.ForScene(stored).ToJson();
                    characterSelections = new(StringComparer.Ordinal);
                    if (!JsonNode.DeepEquals(JsonNode.Parse(expectedSelection.GetRawText()), sceneSelection))
                        differences.Add("scene selection");
                    foreach (var actor in old.GetProperty("characterSelections").EnumerateObject())
                    {
                        var selection = composer.Selections.ForCharacter(stored, actor.Name);
                        var state = JsonSerializer.SerializeToElement(new
                        {
                            selection = selection.ToJson(),
                            outfitMode = outfit.Mode(selection).Id,
                            visibleSlots = outfit.State(selection).Select(row => new
                            {
                                slotId = row.Slot.Id,
                                pieceId = row.Piece.Id,
                                properties = row.Props.ToDictionary(prop => prop.Key, prop => outfit.PropValue(row.Slot.Id, prop, selection))
                            })
                        }, json);
                        characterSelections.Add(actor.Name, state);
                        if (!Equal(state, actor.Value)) differences.Add($"character selection or outfit for {actor.Name}");
                    }
                }
                observed = result;
            }
            catch (Exception error)
            {
                differences.Add(error.Message);
            }

            if (differences.Count != 0)
            {
                failed++;
                problems.Add($"Studio differential {id}: {string.Join(", ", differences)}.");
            }
            results.Add(new { id, differences, managed = observed, stored = storedScene, sceneSelection, characterSelections });
        }
        if (cases.Count != 0) throw new InvalidDataException("Frozen Studio oracle contains unused cases.");
        var edits = CompareEdits(composer, oracle, problems);
        if (output is not null)
            File.WriteAllText(output, JsonSerializer.Serialize(new
            {
                catalogRef = composer.CatalogRef, inputSha256 = hash, failed, cases = results, edits
            }, json));
        Console.WriteLine($"Studio differential: {results.Count - failed}/{results.Count} cases passed.");
    }

    private static List<object> CompareEdits(SceneComposer composer, string oracle, List<string> problems)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(oracle, "studio-edits.json")));
        if (document.RootElement.GetProperty("catalogRef").GetString() != composer.CatalogRef)
            throw new InvalidDataException("The frozen Studio edits use a different catalog.");
        var edits = new List<object>();
        var failed = 0;
        foreach (var item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            var id = item.GetProperty("id").GetString()!;
            var draft = SceneDraft.Parse(item.GetProperty("input").GetRawText());
            var original = draft.Serialize();
            var differences = new List<string>();
            JsonElement? observed = null;
            try
            {
                var actual = composer.Edit(draft, item.GetProperty("request"));
                foreach (var expected in item.GetProperty("managed").EnumerateObject())
                    if (!actual.TryGetProperty(expected.Name, out var value) || !Equal(expected.Value, value))
                        differences.Add(expected.Name);
                if (original != draft.Serialize()) differences.Add("input mutation");
                observed = actual;
            }
            catch (Exception error)
            {
                differences.Add(error.Message);
            }
            if (differences.Count != 0)
            {
                failed++;
                problems.Add($"Studio differential edit {id}: {string.Join(", ", differences)}.");
            }
            edits.Add(new { id, differences, observed });
        }
        Console.WriteLine($"Studio differential edits: {edits.Count - failed}/{edits.Count} passed.");
        return edits;
    }

    private static bool Equal(JsonElement left, JsonElement right) =>
        JsonNode.DeepEquals(JsonNode.Parse(left.GetRawText()), JsonNode.Parse(right.GetRawText()));
}
