using System.IO;
using System.Security.Cryptography;
using System.Text;
using CatgirlsStudio.Core;
using CatgirlsStudio.Engine;

namespace CatgirlsStudio.App;

internal sealed record WorkbenchCatalog(string Version, PromptEngine Engine, GraphDice? Dice);

/// <summary>Owns the versioned workbench engines for the app lifetime so queued work can finish against its source.</summary>
internal sealed class WorkbenchCatalogs(WorkbenchCatalog current, NativeIdentity library,
    byte[] outfits, byte[] prefabs, Func<string, byte[]> resource) : IDisposable
{
    internal const string DefaultVersion = "2.5";
    internal static IReadOnlyList<string> Versions { get; } = ["1", "2", DefaultVersion];
    private sealed record LoadedCatalog(LegacyWorkbenchGraph Graph, WorkbenchCatalog Catalog);
    private readonly object gate = new();
    private readonly Dictionary<string, Task<LoadedCatalog>> legacy = [];
    private bool disposed;

    internal async Task<WorkbenchCatalog> LoadAsync(string version, CancellationToken cancellationToken = default)
    {
        Task<LoadedCatalog> loading;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (version == DefaultVersion) return current;
            if (!legacy.TryGetValue(version, out var previous) || previous.IsFaulted)
            {
                // A cancelled switch can leave the shared load running for a later request.
                _ = previous?.Exception;
                legacy[version] = loading = Task.Run(() => LoadLegacy(version));
            }
            else loading = previous;
        }
        return (await loading.WaitAsync(cancellationToken).ConfigureAwait(false)).Catalog;
    }

    private LoadedCatalog LoadLegacy(string version)
    {
        var expected = version switch
        {
            "1" => "b410c4e2d28b5f5ccd1aaa4c09372e1549106f1b45820150c528689cd126a1d0",
            "2" => "1505bcba08774eb78c97be9f8f41ffd0530fca146d6132a0bea47c132640f38e",
            _ => throw new ArgumentOutOfRangeException(nameof(version))
        };
        var source = resource($"catalogs.{version}.json");
        if (Convert.ToHexStringLower(SHA256.HashData(source)) != expected)
            throw new InvalidDataException($"Catalog {version} does not match the packaged source digest.");

        var catalog = Catalog.Load(Decode(source), Decode(prefabs));
        var graph = LegacyWorkbenchGraph.Open(library, source, outfits, prefabs);
        try
        {
            var outfit = new OutfitEngine(catalog, Decode(outfits), graph);
            StudioNpcBridge.Configure(catalog, graph, outfit.GraphModel);
            var workbench = new WorkbenchCatalog(version, new PromptEngine(catalog, outfit, graph), null);
            return new(graph, workbench);
        }
        catch
        {
            graph.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        Task<LoadedCatalog>[] loads;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            loads = legacy.Values.ToArray();
            legacy.Clear();
        }
        foreach (var load in loads)
            _ = load.ContinueWith(static completed =>
            {
                if (completed.IsCompletedSuccessfully) completed.Result.Graph.Dispose();
                else _ = completed.Exception;
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static string Decode(byte[] bytes) => Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
}
