using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CatgirlsStudio.Engine;

public sealed record NativeIdentity(string Path, string Version, uint AbiVersion, string Sha256);

public sealed class CatgirlEngineException(string operation, uint status, string detail)
    : InvalidOperationException($"Catgirl Engine {operation} failed (status {status}): {detail}")
{
    public uint Status => status;
}

public sealed unsafe class NativeCatalog : IDisposable
{
    private const uint SupportedAbi = 1;
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private readonly CatalogHandle catalog;

    private NativeCatalog(CatalogHandle catalog, NativeIdentity identity)
    {
        this.catalog = catalog;
        Identity = identity;
    }

    public NativeIdentity Identity { get; }

    public static NativeCatalog Open(string libraryPath, string librarySha256, string version,
        ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> graph, ReadOnlySpan<byte> rules)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new PlatformNotSupportedException("The Catgirl Engine SDK requires a Windows x64 process.");

        var path = Path.GetFullPath(libraryPath);
        // Keep the measured file locked against writes and replacement until Windows maps it.
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = Convert.ToHexStringLower(SHA256.HashData(file));
        if (!string.Equals(hash, librarySha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Catgirl Engine DLL hash mismatch for '{path}': expected {librarySha256}, found {hash}.");

        var module = NativeLibrary.Load(path);
        nint nativeCatalog = 0;
        NativeApi? api = null;
        try
        {
            using var process = Process.GetCurrentProcess();
            var loadedPath = process.Modules.Cast<ProcessModule>().Single(entry => entry.BaseAddress == module).FileName;
            if (!string.Equals(path, loadedPath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Catgirl Engine loaded '{loadedPath}' instead of '{path}'.");

            var abiVersion = ((delegate* unmanaged[Cdecl]<uint>)NativeLibrary.GetExport(module, "cge_v1_abi_version"))();
            if (abiVersion != SupportedAbi)
                throw new InvalidDataException($"Catgirl Engine ABI {abiVersion} is incompatible with ABI {SupportedAbi}.");
            var actualVersion = Decode(((delegate* unmanaged[Cdecl]<Utf8View>)NativeLibrary.GetExport(module, "cge_v1_version"))());
            if (actualVersion != version)
                throw new InvalidDataException($"Catgirl Engine version {actualVersion} differs from the SDK version {version}.");

            api = new NativeApi(module);
            fixed (byte* manifestBytes = manifest, graphBytes = graph, ruleBytes = rules)
            {
                var status = api.CatalogOpen(new(manifestBytes, manifest.Length), new(graphBytes, graph.Length),
                    new(ruleBytes, rules.Length), out nativeCatalog, out var error);
                api.Check("catalog open", status, error);
            }
            if (nativeCatalog == 0) throw new InvalidDataException("Catgirl Engine returned an empty catalog handle.");
            var identity = new NativeIdentity(loadedPath, actualVersion, abiVersion, hash);
            var handle = new CatalogHandle(nativeCatalog, module, api);
            nativeCatalog = 0;
            module = 0;
            try { return new(handle, identity); }
            catch
            {
                handle.Dispose();
                throw;
            }
        }
        catch
        {
            if (nativeCatalog != 0) api!.CatalogRelease(nativeCatalog);
            if (module != 0) NativeLibrary.Free(module);
            throw;
        }
    }

    public JsonDocument GraphMetadata() => ReadGraph(0, 0);

    internal JsonDocument GraphDimensions() => ReadGraph(3, ulong.MaxValue);

    private JsonDocument ReadGraph(uint section, ulong count)
    {
        var added = false;
        try
        {
            catalog.DangerousAddRef(ref added);
            var status = catalog.Api.GraphRead(catalog.DangerousGetHandle(), section, 0, count, out var result, out var error);
            return catalog.Api.ReadResult("graph read", status, result, error);
        }
        finally { if (added) catalog.DangerousRelease(); }
    }

    public JsonDocument Query(string draft, string request) => Execute(SceneOperation.Query, draft, request);

    internal JsonDocument ExecuteStudio(string operation, JsonElement input, JsonElement? request)
    {
        var kind = operation switch
        {
            "studioProject" => SceneOperation.StudioProject,
            "studioSelection" => SceneOperation.StudioSelection,
            "studioEdit" => SceneOperation.StudioEdit,
            "studioOutfit" => SceneOperation.StudioOutfit,
            "studioNpc" => SceneOperation.StudioNpc,
            "weightedRank" => SceneOperation.WeightedRank,
            "weightedSample" => SceneOperation.WeightedSample,
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown Studio graph operation.")
        };
        return Execute(kind, input.GetRawText(), request?.GetRawText());
    }

    private JsonDocument Execute(SceneOperation operation, string draft, string? request = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var input = Utf8.GetBytes(draft);
        var options = request is null ? [] : Utf8.GetBytes(request);
        var added = false;
        try
        {
            catalog.DangerousAddRef(ref added);
            fixed (byte* inputBytes = input, optionBytes = options)
            {
                var status = catalog.Api.SceneExecute(catalog.DangerousGetHandle(), (uint)operation,
                    new(inputBytes, input.Length), new(optionBytes, options.Length), out var result, out var error);
                return catalog.Api.ReadResult(operation.ToString(), status, result, error);
            }
        }
        finally { if (added) catalog.DangerousRelease(); }
    }

    public void Dispose() => catalog.Dispose();

    private static ReadOnlySpan<byte> Bytes(Utf8View view) => new(view.Data, checked((int)view.Size));
    private static string Decode(Utf8View view) => Utf8.GetString(Bytes(view));

    private enum SceneOperation : uint
    {
        Query = 3,
        StudioProject = 5,
        StudioSelection = 6,
        StudioEdit = 7,
        StudioOutfit = 8,
        StudioNpc = 10,
        WeightedRank = 11,
        WeightedSample = 12
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Utf8View(byte* data, int size)
    {
        public readonly byte* Data = data;
        public readonly ulong Size = (ulong)size;
    }

    private sealed class CatalogHandle : SafeHandle
    {
        private readonly nint module;
        public NativeApi Api { get; }

        public CatalogHandle(nint catalog, nint module, NativeApi api) : base(0, ownsHandle: true)
        {
            this.module = module;
            Api = api;
            SetHandle(catalog);
        }

        public override bool IsInvalid => handle == 0;

        protected override bool ReleaseHandle()
        {
            Api.CatalogRelease(handle);
            NativeLibrary.Free(module);
            return true;
        }
    }

    private sealed class NativeApi(nint module)
    {
        public readonly delegate* unmanaged[Cdecl]<Utf8View, Utf8View, Utf8View, out nint, out nint, uint> CatalogOpen =
            (delegate* unmanaged[Cdecl]<Utf8View, Utf8View, Utf8View, out nint, out nint, uint>)NativeLibrary.GetExport(module, "cge_v1_catalog_open");
        public readonly delegate* unmanaged[Cdecl]<nint, void> CatalogRelease =
            (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(module, "cge_v1_catalog_release");
        public readonly delegate* unmanaged[Cdecl]<nint, uint, ulong, ulong, out nint, out nint, uint> GraphRead =
            (delegate* unmanaged[Cdecl]<nint, uint, ulong, ulong, out nint, out nint, uint>)NativeLibrary.GetExport(module, "cge_v1_graph_read");
        public readonly delegate* unmanaged[Cdecl]<nint, uint, Utf8View, Utf8View, out nint, out nint, uint> SceneExecute =
            (delegate* unmanaged[Cdecl]<nint, uint, Utf8View, Utf8View, out nint, out nint, uint>)NativeLibrary.GetExport(module, "cge_v1_scene_execute");
        private readonly delegate* unmanaged[Cdecl]<nint, Utf8View> bufferView =
            (delegate* unmanaged[Cdecl]<nint, Utf8View>)NativeLibrary.GetExport(module, "cge_v1_buffer_view");
        private readonly delegate* unmanaged[Cdecl]<nint, void> bufferRelease =
            (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(module, "cge_v1_buffer_release");

        public void Check(string operation, uint status, nint error)
        {
            try
            {
                if (status != 0)
                    throw new CatgirlEngineException(operation, status, error == 0 ? "No diagnostic was returned." : Decode(bufferView(error)));
            }
            finally { if (error != 0) bufferRelease(error); }
        }

        public JsonDocument ReadResult(string operation, uint status, nint result, nint error)
        {
            try
            {
                Check(operation, status, error);
                if (result == 0) throw new InvalidDataException($"Catgirl Engine {operation} returned an empty result handle.");
                // JsonDocument retains its UTF-8 input beyond the lifetime of the native buffer.
                return JsonDocument.Parse(Bytes(bufferView(result)).ToArray());
            }
            finally { if (result != 0) bufferRelease(result); }
        }
    }
}
