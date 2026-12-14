using System.Reflection;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.Engine;

public sealed record GraphPackageIdentity(NativeIdentity Library, string SdkId, string CatalogRef, string GraphSha256,
    IReadOnlyDictionary<string, string> Sources, JsonElement Statistics);

public sealed class PackagedCatgirlEngine : IDisposable
{
    private const string DllName = "CatgirlEngine.dll";
    private const string CatalogRef = "sha256:a910cbc66238b0e4b7bda8e8320a3f7bd7a78934edbba78e98dc6f7d50b44d1c";
    private const string GraphSha256 = "f78e0f5957de25d7d0e1db4fe3afce15b13a9954b5dc0b50c0d81b76e06ca614";

    private PackagedCatgirlEngine(NativeCatalog catalog, GraphPackageIdentity identity)
    {
        Catalog = catalog;
        Identity = identity;
        Studio = new StudioGraphTransport(catalog);
        Weighted = new StudioWeightedSelection(Studio, ReadDimensions, identity.CatalogRef, identity.SdkId);
    }

    public NativeCatalog Catalog { get; }
    public GraphPackageIdentity Identity { get; }
    public IStudioGraphTransport Studio { get; }
    public StudioWeightedSelection Weighted { get; }

    public static PackagedCatgirlEngine Open(IReadOnlyDictionary<string, byte[]> sourceFiles, string runtimeCache)
    {
        using var sdk = JsonDocument.Parse(Resource("sdk.json"));
        var manifest = sdk.RootElement;
        var sdkVersion = typeof(PackagedCatgirlEngine).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "CatgirlEngineSdkVersion").Value!;
        const string runtime = "bin/" + DllName;
        if (manifest.GetProperty("schemaVersion").GetString() != "catgirl.graph-engine-sdk/1" ||
            manifest.GetProperty("product").GetString() != "CatgirlEngine" ||
            manifest.GetProperty("version").GetString() != sdkVersion ||
            manifest.GetProperty("abiVersion").GetUInt32() != 1 ||
            manifest.GetProperty("platform").GetString() != "win-x64" ||
            manifest.GetProperty("configuration").GetString() != "Release" ||
            manifest.GetProperty("runtime").GetString() != runtime)
            throw new InvalidDataException("Invalid CatgirlEngine SDK manifest.");
        var sdkId = manifest.GetProperty("sdkId").GetString()!;
        if (sdkId != ManifestId(manifest))
            throw new InvalidDataException("The Catgirl Engine SDK manifest identity does not match its contents.");
        var dllHash = manifest.GetProperty("files").GetProperty(runtime).GetString()!;

        var sceneManifest = Resource("scene-manifest.json");
        using var dataset = JsonDocument.Parse(sceneManifest);
        var sourceHashes = sourceFiles.ToDictionary(file => file.Key, file => Hash(file.Value), StringComparer.Ordinal);
        var files = dataset.RootElement.GetProperty("files");
        if (SceneCatalog.Reference(sourceHashes) != CatalogRef ||
            dataset.RootElement.GetProperty("catalogRef").GetString() != CatalogRef ||
            files.EnumerateObject().Count() != sourceHashes.Count ||
            sourceHashes.Any(file => files.GetProperty(file.Key).GetString() != file.Value))
            throw new InvalidDataException("The Catgirl Engine catalog differs from the four Studio resources.");

        var graph = Resource("graph.json");
        if (dataset.RootElement.GetProperty("graphSha256").GetString() != GraphSha256 || Hash(graph) != GraphSha256)
            throw new InvalidDataException("The Catgirl Engine graph differs from the pinned Studio dataset.");
        var catalog = NativeCatalog.Open(ExtractRuntime(runtimeCache, dllHash), dllHash, sdkVersion,
            sceneManifest, graph, sourceFiles["scene25.json"]);
        try
        {
            using var metadata = catalog.GraphMetadata();
            var graphMetadata = metadata.RootElement;
            var statistics = graphMetadata.GetProperty("statistics");
            var sources = graphMetadata.GetProperty("sources");
            if (graphMetadata.GetProperty("catalogRef").GetString() != CatalogRef ||
                sourceHashes.Any(file => sources.GetProperty(Path.GetFileNameWithoutExtension(file.Key))
                    .GetProperty("sha256").GetString() != file.Value))
                throw new InvalidDataException("The loaded Catgirl Engine returned unexpected catalog sources.");
            if (statistics.GetProperty("vertices").GetInt32() != 7387 || statistics.GetProperty("edges").GetInt32() != 13266 ||
                statistics.GetProperty("dimensions").GetInt32() != 93)
                throw new InvalidDataException("The loaded Catgirl Engine returned unexpected catalog statistics.");
            return new(catalog, new(catalog.Identity, sdkId, CatalogRef, GraphSha256, sourceHashes, statistics.Clone()));
        }
        catch
        {
            catalog.Dispose();
            throw;
        }
    }

    public void Dispose() => Catalog.Dispose();

    private JsonElement ReadDimensions()
    {
        using var result = Catalog.GraphDimensions();
        return result.RootElement.Clone();
    }

    private static byte[] Resource(string name)
    {
        using var stream = typeof(PackagedCatgirlEngine).Assembly.GetManifestResourceStream("CatgirlsStudio.Engine." + name)
            ?? throw new InvalidDataException($"Catgirl Engine resource '{name}' is missing. Build with the packaged SDK.");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static string ExtractRuntime(string cache, string hash)
    {
        if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigitLower))
            throw new InvalidDataException("Invalid Catgirl Engine DLL digest in the SDK manifest.");
        var folder = Path.GetFullPath(Path.Combine(cache, hash));
        var path = Path.Combine(folder, DllName);
        var bytes = Resource(DllName);
        if (Hash(bytes) != hash)
            throw new InvalidDataException("The Catgirl Engine DLL embedded in Studio differs from the SDK manifest.");
        if (File.Exists(path)) return path;
        Directory.CreateDirectory(folder);
        var temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                file.Write(bytes);
            try { File.Move(temporary, path); }
            catch (IOException) when (File.Exists(path))
            {
                // Another Studio process may publish the same bytes first. Open verifies the winner's digest.
            }
            return path;
        }
        finally { File.Delete(temporary); }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static string ManifestId(JsonElement manifest)
    {
        using var bytes = new MemoryStream();
        using (var writer = new Utf8JsonWriter(bytes, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            WriteCanonical(writer, manifest, omitSdkId: true);
        return "sha256:" + Hash(bytes.ToArray());
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value, bool omitSdkId = false)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject().OrderBy(row => row.Name, StringComparer.Ordinal))
                {
                    if (omitSdkId && property.NameEquals("sdkId")) continue;
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var child in value.EnumerateArray()) WriteCanonical(writer, child);
                writer.WriteEndArray();
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }
}
