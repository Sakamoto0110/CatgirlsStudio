using System.IO;
using System.Text.Json;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.App.Studio;

internal sealed class SceneStore
{
    static string Root => Path.Combine(AppPaths.Data, "scenes25");
    static string Current => Path.Combine(Root, "current.json");
    static string Favorites => Path.Combine(Root, "favorites");

    public SceneDraft? Load() => File.Exists(Current) ? SceneDraft.Parse(File.ReadAllText(Current)) : null;
    public void Save(SceneDraft draft) => Write(Current, draft.Serialize());

    public SceneDraft Import(string path, SceneComposer composer)
    {
        var text = File.ReadAllText(path);
        using var json = JsonDocument.Parse(text);
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Era esperado um documento JSON de cena.");
        if (root.TryGetProperty("schemaVersion", out _) || root.TryGetProperty("characters", out _))
            return SceneDraft.Parse(text);
        if (!root.TryGetProperty("values", out _) && !root.TryGetProperty("selection", out _))
            throw new JsonException("O arquivo não contém uma seleção legada.");
        return composer.Selections.FromLegacy(root, composer.CatalogRef);
    }

    public IReadOnlyList<string> SavedFavorites() => Directory.Exists(Favorites)
        ? Directory.EnumerateFiles(Favorites, "*.json").Order().ToArray() : [];

    public void SaveFavorite(string name, SceneDraft draft)
    {
        var invalid = Path.GetInvalidFileNameChars();
        name = new string(name.Trim().Where(c => !invalid.Contains(c)).Take(70).ToArray()).TrimEnd('.');
        if (name.Length == 0) name = "Cena";
        Write(Path.Combine(Favorites, $"{name}-{Guid.NewGuid():N}.json"), draft.Serialize());
    }

    public void PreserveOriginal(SceneDraft draft) =>
        Write(Path.Combine(Root, $"original-{Guid.NewGuid():N}.json"), draft.Serialize());

    public static void Write(string path, string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, overwrite: true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
