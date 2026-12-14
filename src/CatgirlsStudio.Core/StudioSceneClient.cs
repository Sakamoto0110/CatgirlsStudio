using System.Text.Json;

namespace CatgirlsStudio.Core;

internal sealed class StudioSceneClient(IStudioGraphTransport transport)
{
    public JsonElement Project(SceneDraft draft)
    {
        var result = transport.Execute("studioProject", DraftInput(draft));
        if (result.GetProperty("schemaVersion").GetString() != "catgirl.studio-projection/1")
            throw new InvalidDataException("Unsupported Studio scene projection.");
        return result;
    }

    public Selection SelectionFor(SceneDraft draft, string? characterId)
    {
        var result = transport.Execute("studioSelection", DraftInput(draft), Request(new { characterId }));
        return ReadSelection(result.GetProperty("selection"));
    }

    public JsonElement Edit(SceneDraft draft, object request) => Edit(DraftInput(draft), request);
    public JsonElement Edit(JsonElement input, object request) => transport.Execute("studioEdit", input, Request(request));

    public static SceneDraft ReadDraft(JsonElement result) => SceneDraft.Parse(result.GetProperty("draft").GetRawText());

    public static Selection ReadSelection(JsonElement row)
    {
        var selection = new Selection { PrefabId = row.GetProperty("prefabId").GetString()! };
        foreach (var value in row.GetProperty("values").EnumerateObject())
        {
            if (value.Value.ValueKind == JsonValueKind.Array)
                selection.Lists.Add(value.Name, value.Value.EnumerateArray().Select(item => item.GetString()!).ToList());
            else
                selection.Values.Add(value.Name, value.Value.GetString()!);
        }
        if (row.TryGetProperty("lists", out var lists))
            foreach (var list in lists.EnumerateObject())
                selection.Lists.Add(list.Name, list.Value.EnumerateArray().Select(item => item.GetString()!).ToList());
        foreach (var value in row.GetProperty("custom").EnumerateObject())
            selection.Custom.Add(value.Name, value.Value.GetString()!);
        return selection;
    }

    private static JsonElement DraftInput(SceneDraft draft) => JsonSerializer.SerializeToElement(draft, SceneDraft.Json);
    private static JsonElement Request(object request) => JsonSerializer.SerializeToElement(request, JsonSerializerOptions.Web);
}
