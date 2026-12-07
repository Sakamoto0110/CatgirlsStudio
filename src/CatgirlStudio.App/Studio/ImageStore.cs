using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CatgirlStudio.App.Studio;

/// <summary>A generated image and its .json (prompt, selection, model, cost...).</summary>
internal sealed class StoredImage(string id, string path, JsonObject meta, string outputRoot, string metadataFolder)
{
    public string Id { get; } = id;
    public string Path { get; } = path;
    public JsonObject Meta { get; } = meta;
    public string OutputRoot { get; } = outputRoot;
    public string MetadataFolder { get; } = metadataFolder;

    string? S(string key) => Meta[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    public string Kind => S("kind") ?? "generate";
    public string Model => S("model") ?? "";
    public string Quality => S("quality") ?? "";
    public string Size => S("size") ?? "";
    public string InputSize => S("sourceSize") ?? Size;
    public string ShownSize => (S("savedSize") ?? Size).Replace('x', '×');
    public string Background => S("background") ?? "auto";
    public string? Parent => S("parent");
    public string Prompt => S("prompt") ?? "";
    public bool IsUpscaled => Kind == "upscale";
    public ulong? LocalSeed => LocalGeneration.IsLocal(Model) && Meta["localGeneration"] is JsonObject local &&
        local["seed"] is JsonValue value && value.TryGetValue<ulong>(out var seed) ? seed : null;
    /// <summary>A generation whose prompt was edited by hand (not the one the selection builds).</summary>
    public bool HandEdited => Kind is "generate" or "upscale" && Meta["handEdited"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    public double? CostUsd => Meta["costUsd"] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
    /// <summary>The batch this image came from, or null.</summary>
    public string? BatchId => Meta["batch"]?["id"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    /// <summary>The NPC this image belongs to, or null.</summary>
    public string? NpcId => Meta["npc"]?["id"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    /// <summary>"Mia · Expressão: Feliz" for an NPC's image, or null.</summary>
    public string? NpcCaption => Meta["npc"] is JsonObject n && n["name"] is JsonValue name && name.TryGetValue<string>(out var who)
        ? who + (n["label"] is JsonValue l && l.TryGetValue<string>(out var what) ? " · " + what : "") : null;
    /// <summary>"Gerada", "Ajuste" or "Com referência", as the gallery says it.</summary>
    public string KindName => Kind switch { "edit" => "Ajuste", "reference" => "Com referência", "upscale" => "Ampliação", _ => "Gerada" };
    public JsonNode? Selection => Meta["selection"];
    public (int W, int H)? Crop => Meta["crop"] is JsonArray a && a.Count == 2 ? (a[0]!.GetValue<int>(), a[1]!.GetValue<int>()) : null;
    public string FileName => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path)!;
}

/// <summary>Stores PNGs, manifests and thumbnails and reads earlier root-level sidecars.</summary>
internal sealed partial class ImageStore
{
    [GeneratedRegex(@"^\d{8}-\d{6}-[\w-]{1,96}$")] private static partial Regex IdRx();
    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly IReadOnlyDictionary<string, string> ModelFolders = new Dictionary<string, string>
    {
        ["local:noobai"] = "NoobAI",
        ["local:pony"] = "Pony",
        ["local:sdxl"] = "SDXL",
        ["local:sd15"] = "SD15",
        ["local:illustrious"] = "Illustrious",
        ["local:realvis"] = "RealisticVision",
        ["gpt-image-2.6-sunburst"] = "Sunburst",
        ["gpt-image-2.6-flare"] = "Flare"
    };
    const string UpscaledFolder = "upscaled";
    readonly Lock reserve = new();

    internal static string LegacyFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Catgirls", "api");

    internal OutputFolderSettings Output { get; }
    public string Folder => Output.Folder;

    /// <summary>Raised after an image and its .json are on disk (the gallery reloads on it).</summary>
    public event Action<StoredImage>? Saved;

    public ImageStore(string folder) : this(folder, null) { }

    ImageStore(string folder, string? settings)
    {
        Output = new(folder, settings);
    }

    internal static ImageStore Open(string data, string? explicitOutput) => explicitOutput is { } folder
        ? new ImageStore(folder)
        : new ImageStore(Path.Combine(data, "images"), Path.Combine(data, "image-output.json"));

    static string ManifestFolder(string folder) => Path.Combine(folder, "manifests");
    static string ThumbFolder(string folder) => Path.Combine(folder, "thumbs");
    static string ModelFolder(string root, string model) =>
        ModelFolders.TryGetValue(model, out var name) ? Path.Combine(root, name) : root;

    static IEnumerable<string> LibraryFolders(string root) =>
        ModelFolders.Values.Select(name => Path.Combine(root, name)).Prepend(root);

    internal static void PrepareOutput(string root, string model)
    {
        OutputFolderSettings.Prepare(root, create: false);
        var folder = ModelFolder(root, model);
        OutputFolderSettings.Prepare(folder);
        OutputFolderSettings.Prepare(ManifestFolder(folder));
        OutputFolderSettings.Prepare(ThumbFolder(folder));
    }

    public StoredImage Save(byte[] png, JsonObject meta, string? prefabId, string? folder = null)
    {
        var label = Regex.Replace(prefabId ?? "", @"[^\w-]", "");
        label = label.Length == 0 ? "img" : label[..Math.Min(40, label.Length)];
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var id = $"{DateTime.Now:yyyyMMdd-HHmmss}-{label}-{suffix}";
        return Write(folder ?? Folder, id, png, meta, upscaled: false);
    }

    StoredImage Write(string root, string id, byte[] png, JsonObject meta, bool upscaled)
    {
        var (w, h) = Png.SizeOf(png);
        var thumbnail = Png.Thumbnail(png, 260);
        var folder = ModelFolder(root, meta["model"]?.GetValue<string>() ?? "");
        var file = id + ".png";
        var nestedUpscale = upscaled && !OutputFolderSettings.Same(folder, root);
        var imageFolder = nestedUpscale ? Path.Combine(folder, UpscaledFolder) : folder;
        StoredImage image;
        lock (reserve)
        {
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
            Directory.CreateDirectory(imageFolder);
            Directory.CreateDirectory(ManifestFolder(folder));
            Directory.CreateDirectory(ThumbFolder(folder));
            var path = Path.Combine(imageFolder, file);
            var manifest = Path.Combine(ManifestFolder(folder), id + ".json");
            var thumb = Path.Combine(ThumbFolder(folder), id + ".png");
            meta["id"] = id;
            meta["file"] = nestedUpscale ? $"{UpscaledFolder}/{file}" : file;
            meta["savedSize"] = $"{w}x{h}";
            var suffix = "." + Guid.NewGuid().ToString("N") + ".tmp";
            var pngTemp = path + suffix;
            var thumbTemp = thumb + suffix;
            var manifestTemp = manifest + suffix;
            bool movedImage = false, movedThumb = false, complete = false;
            try
            {
                File.WriteAllBytes(pngTemp, png);
                File.WriteAllBytes(thumbTemp, thumbnail);
                File.WriteAllText(manifestTemp, meta.ToJsonString(Pretty));
                File.Move(pngTemp, path);
                movedImage = true;
                File.Move(thumbTemp, thumb);
                movedThumb = true;
                // Readers only see the record after the image and thumbnail are available.
                File.Move(manifestTemp, manifest);
                complete = true;
            }
            finally
            {
                if (!complete)
                {
                    DeleteIfPresent(pngTemp);
                    DeleteIfPresent(thumbTemp);
                    DeleteIfPresent(manifestTemp);
                    if (movedImage) DeleteIfPresent(path);
                    if (movedThumb) DeleteIfPresent(thumb);
                }
            }
            image = new StoredImage(id, path, meta, root, folder);
        }
        Saved?.Invoke(image);
        return image;
    }

    static void DeleteIfPresent(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public StoredImage? Get(string? id, string? preferredFolder = null) => id is not null && IdRx().IsMatch(id)
        ? Output.Lookup(preferredFolder).Select(folder => GetAt(folder, id)).FirstOrDefault(image => image is not null)
        : null;

    internal static StoredImage? GetAt(string root, string? id) => id is not null && IdRx().IsMatch(id)
        ? LibraryFolders(root).Select(folder => ReadAt(root, folder, id)).FirstOrDefault(image => image is not null)
        : null;

    static StoredImage? ReadAt(string root, string folder, string id) => IdRx().IsMatch(id)
        ? Read(root, folder, Path.Combine(ManifestFolder(folder), id + ".json"), id) ??
            Read(root, folder, Path.Combine(folder, id + ".json"), id)
        : null;

    static StoredImage? Read(string root, string folder, string jsonPath, string expectedId)
    {
        try
        {
            if (!File.Exists(jsonPath) || JsonNode.Parse(File.ReadAllText(jsonPath)) is not JsonObject meta) return null;
            var file = meta["file"]?.GetValue<string>();
            var id = meta["id"]?.GetValue<string>();
            if (id is null || !string.Equals(id, expectedId, StringComparison.OrdinalIgnoreCase) ||
                file is null || !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return null;
            var imageFolder = folder;
            if (file.StartsWith(UpscaledFolder + "/", StringComparison.OrdinalIgnoreCase) && meta["kind"]?.GetValue<string>() == "upscale")
            {
                file = file[(UpscaledFolder.Length + 1)..];
                imageFolder = Path.Combine(folder, UpscaledFolder);
            }
            if (file != Path.GetFileName(file)) return null;
            var path = Path.Combine(imageFolder, file);
            return File.Exists(path) ? new StoredImage(id, path, meta, root, folder) : null;
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Newest first.</summary>
    public List<StoredImage> Recent(int limit)
    {
        var root = Folder;
        return LibraryFolders(root).SelectMany(folder => ManifestIds(ManifestFolder(folder)).Concat(ManifestIds(folder))
                .Distinct(StringComparer.OrdinalIgnoreCase).Select(id => (Folder: folder, Id: id)))
            .OrderByDescending(entry => entry.Id, StringComparer.OrdinalIgnoreCase)
            .Select(entry => ReadAt(root, entry.Folder, entry.Id)).OfType<StoredImage>()
            .DistinctBy(image => image.Id, StringComparer.OrdinalIgnoreCase).Take(limit).ToList();
    }

    static IEnumerable<string> ManifestIds(string folder)
    {
        try { return Directory.GetFiles(folder, "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>A small PNG in thumbs\, made on first use.</summary>
    public string ThumbPath(StoredImage img)
    {
        var thumb = Path.Combine(ThumbFolder(img.MetadataFolder), img.Id + ".png");
        if (File.Exists(thumb)) return thumb;
        var temp = thumb + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(ThumbFolder(img.MetadataFolder));
            File.WriteAllBytes(temp, Png.Thumbnail(File.ReadAllBytes(img.Path), 260));
            File.Move(temp, thumb);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { return File.Exists(thumb) ? thumb : img.Path; }
        finally { DeleteIfPresent(temp); }
        return thumb;
    }

    static string UpscaleSuffix(int scale, bool tta) => $"{scale}x" + (tta ? "-tta" : "");
    static string UpscaledId(StoredImage source, int scale, bool tta) => source.Id + "-up-" + UpscaleSuffix(scale, tta);

    public string? UpscaledPath(StoredImage img, int scale, bool tta)
    {
        var modern = GetAt(img.OutputRoot, UpscaledId(img, scale, tta));
        if (modern is { IsUpscaled: true } && string.Equals(modern.Parent, img.Id, StringComparison.OrdinalIgnoreCase))
            return modern.Path;
        var path = Path.Combine(img.Folder, UpscaleSuffix(scale, tta), img.FileName);
        return File.Exists(path) ? path : null;
    }

    internal string SaveUpscaled(StoredImage original, UpscaleOptions options, byte[] png)
    {
        if (UpscaledPath(original, options.Scale, options.Tta) is { } existing) return existing;
        var size = Png.SizeOf(png);
        var meta = original.Meta.DeepClone().AsObject();
        meta["kind"] = "upscale";
        meta["created"] = DateTime.Now.ToString("s");
        meta["parent"] = original.Id;
        meta["size"] = $"{size.Width}x{size.Height}";
        meta["sourceSize"] = original.Size;
        meta["crop"] = null;
        meta["costUsd"] = 0.0;
        meta["transport"] = "realesrgan";
        meta["imageSha256"] = Convert.ToHexStringLower(SHA256.HashData(png));
        meta["upscale"] = new JsonObject { ["scale"] = options.Scale, ["tta"] = options.Tta };
        meta.Remove("usage");
        meta.Remove("requestId");
        return Write(original.OutputRoot, UpscaledId(original, options.Scale, options.Tta), png, meta, upscaled: true).Path;
    }

    internal static StoredImage InputOf(StoredImage image) => !image.IsUpscaled ? image :
        GetAt(image.OutputRoot, image.Parent) ?? throw new StudioException("A imagem original desta ampliação não está disponível.");
}
