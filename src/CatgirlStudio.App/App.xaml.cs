using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CatgirlStudio.App.Studio;
using CatgirlStudio.App.Theme;
using CatgirlStudio.Core;
using CatgirlStudio.Engine;

namespace CatgirlStudio.App;

/// <summary>Where the app keeps its state (selection, favorites, studio settings).</summary>
internal static class AppPaths
{
    public static string Data { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CatgirlStudio-2.5");
}

/// <summary>
///   CatgirlStudio.exe                    the app
///   --simulate                           draw simulated images for either provider (--fake is an alias)
///   --out DIR                            save images in an explicit experimental folder
///   --data DIR                           keep experimental state outside the default CatgirlStudio-2.5 folder
///   --accent #RRGGBB                     try another accent color (the default is in Theme.xaml)
///   --screenshot FILE                    save a picture of the window once it is shown, then quit
///   --fake --selftest FILE               walk the main flow and write what happened to FILE (+ FILE.png)
///   --fake --catgirl-engine-report FILE    exercise native scene rules and report the loaded SDK identity
///   --fake --weighted-scene-report FILE --weighted-pilot FILE    test weighted scene authoring without showing a window
///   --layout-report FILE                 render and exercise the workbench offscreen with disposable state
///   --workflow-report FILE               verify upscaling, output folders and toolbar interaction offscreen
///   --catalog-report FILE                verify all runtime catalog switches offscreen with simulation
/// </summary>
public partial class App : Application
{
    private PackagedCatgirlEngine? catgirlEngine;
    private WorkbenchCatalogs? workbenchCatalogs;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        System.Diagnostics.Debug.WriteLine("Starting CatGirlStudio.");
        var args = e.Args;
        if (Arg(args, "--data") is { } data) AppPaths.Data = Path.GetFullPath(data);
        ThemeColors.Apply(Resources, Arg(args, "--accent"));

        var weightedReport = Arg(args, "--weighted-scene-report");
        if (weightedReport is null)
        {
            Start(args);
            return;
        }
        try
        {
            if (!SimulationRequested(args) || Arg(args, "--data") is null || Arg(args, "--out") is null ||
                Arg(args, "--weighted-pilot") is null)
                throw new ArgumentException("A weighted scene report requires --simulate, --data, --out and --weighted-pilot.");
            Start(args, weightedReport);
        }
        catch (Exception error)
        {
            WeightedSceneSelfTest.Failure(weightedReport, error);
            Shutdown(1);
        }
    }

    void Start(string[] args, string? weightedReport = null)
    {
        var files = new[] { "catalog.json", "outfits.json", "prefabs.json", "scene25.json" }
            .ToDictionary(file => file, Resource);
        var graphReport = Arg(args, "--catgirl-engine-report");
        if (graphReport is not null && (!SimulationRequested(args) || Arg(args, "--data") is null))
            throw new ArgumentException("--catgirl-engine-report requires --simulate and a disposable --data directory.");
        var checkpointReport = Arg(args, "--checkpoint-report");
        var (api, localEnabled) = ImageTransports(args);
        LocalGeneration.Enabled = localEnabled;
        var output = Arg(args, "--out") is { } requestedOutput ? Path.GetFullPath(requestedOutput) : null;
        if (IsProtectedPath(AppPaths.Data) || output is not null && IsProtectedPath(output))
            throw new InvalidOperationException("Use experimental paths outside the stable Studio folders.");
        var cache = Arg(args, "--data") is not null
            ? Path.Combine(AppPaths.Data, "catgirl-engine")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CatgirlStudio-2.5", "catgirl-engine");
        catgirlEngine = PackagedCatgirlEngine.Open(files, cache);
        var catalog = Catalog.Load(Decode(files["catalog.json"]), Decode(files["prefabs.json"]));
        var outfit = new OutfitEngine(catalog, Decode(files["outfits.json"]), catgirlEngine.Studio);
        StudioNpcBridge.Configure(catalog, catgirlEngine.Studio, outfit.GraphModel);
        var engine = new PromptEngine(catalog, outfit, catgirlEngine.Studio);
        LocalWorkflow.Configure(engine);
        var shared = SceneCatalog.Load(files["scene25.json"], catalog, engine.SelectionRules);
        var reference = catgirlEngine.Identity.CatalogRef;
        var composer = new SceneComposer(new SceneSelections(engine, catgirlEngine.Studio), shared, reference, catgirlEngine.Studio);
        var store = ImageStore.Open(AppPaths.Data, output);
        if (weightedReport is not null)
        {
            WeightedSceneSelfTest.Run(weightedReport, Arg(args, "--weighted-pilot")!, composer, new Generation(api, store), catgirlEngine);
            Shutdown(0);
            return;
        }

        GraphDice? dice = null;
        try { dice = new GraphDice(composer, catgirlEngine.Weighted, Resource("weights-v4.json")); }
        catch (Exception error) when (error is InvalidOperationException or InvalidDataException or System.Text.Json.JsonException)
        {
            System.Diagnostics.Trace.TraceWarning("Workbench weights are unavailable: {0}", error.Message);
        }
        var currentCatalog = new WorkbenchCatalog(WorkbenchCatalogs.DefaultVersion, engine, dice);
        workbenchCatalogs = new(currentCatalog, catgirlEngine.Identity.Library,
            files["outfits.json"], files["prefabs.json"], Resource);
        if (Arg(args, "--catalog-report") is { } catalogReport)
        {
            if (!SimulationRequested(args) || Arg(args, "--data") is null || output is null || File.Exists(catalogReport))
                throw new ArgumentException("A catalog report requires --simulate, --data, --out and a new report path.");
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Dispatcher.InvokeAsync(async () => Shutdown(await CatalogSwitchSelfTest.Run(catalogReport,
                selected => new MainWindow(new Workbench(engine, transient: true, dice: dice), api, store, composer,
                    catgirlEngine.Weighted, selected), workbenchCatalogs, store, Resource,
                load => new WorkbenchCatalogs(currentCatalog,
                    catgirlEngine.Identity.Library, files["outfits.json"], files["prefabs.json"], load))));
            return;
        }
        if (Arg(args, "--workflow-report") is { } workflowReport)
        {
            if (Arg(args, "--data") is null || output is null || File.Exists(workflowReport) ||
                File.Exists(Path.Combine(AppPaths.Data, "studio.json")))
                throw new ArgumentException("A workflow report requires fresh --data, --out and report paths.");
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Dispatcher.InvokeAsync(async () =>
                Shutdown(await StudioWorkflowSelfTest.Run(workflowReport, engine, RequireWeights(), store, composer, catgirlEngine.Weighted)));
            return;
        }
        if (Arg(args, "--layout-report") is { } layoutReport)
        {
            if (Arg(args, "--data") is null || Arg(args, "--out") is null || File.Exists(layoutReport))
                throw new ArgumentException("A layout report requires --data, --out and a new report path.");
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Dispatcher.InvokeAsync(() => Shutdown(WorkbenchLayoutTest.Run(layoutReport,
                () => new MainWindow(new Workbench(engine, transient: true, dice: dice), api, store, composer,
                    catgirlEngine.Weighted, workbenchCatalogs))));
            return;
        }
        if (checkpointReport is { } reportPath)
        {
            if (Arg(args, "--data") is null || Arg(args, "--out") is null ||
                File.Exists(reportPath) || File.Exists(Path.Combine(AppPaths.Data, "state.json")))
                throw new ArgumentException("Use fresh --data, --out and report paths for the checkpoint report.");
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Dispatcher.InvokeAsync(async () =>
            {
                var result = await CheckpointTest.Run(reportPath, engine, RequireWeights(), store, composer, catgirlEngine.Weighted, localEnabled);
                Shutdown(result);
            });
            return;
        }
        var window = new MainWindow(new Workbench(engine, dice: dice), api, store, composer,
            catgirlEngine.Weighted, workbenchCatalogs);
        MainWindow = window;
        // the batch window only hides when closed, so the app ends with the main window
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        if (Arg(args, "--screenshot") is { } shot)
            window.ContentRendered += async (_, _) => { await Task.Delay(800); Snap(window, shot); window.Close(); };
        if (Arg(args, "--selftest") is { } report && api.Fake)
            window.ContentRendered += async (_, _) => await SelfTest.Run(window, report);
        if (graphReport is not null)
            window.ContentRendered += (_, _) => Shutdown(CatgirlEngineSelfTest.Run(window, composer, catgirlEngine!, graphReport));
        if (args.Contains("--scenes"))
            window.ContentRendered += (_, _) => window.ShowScenes();
        window.Show();

        GraphDice RequireWeights() => dice ?? throw new InvalidDataException("This report requires compatible v4 weights.");
    }

    static bool SimulationRequested(string[] args) => args.Contains("--simulate") || args.Contains("--fake");

    internal static (IImageApi Cloud, bool LocalEnabled) ImageTransports(string[] args)
    {
        if (SimulationRequested(args) || args.Contains("--selftest") || args.Contains("--layout-report") ||
            args.Contains("--workflow-report")) return (new FakeImages(), false);
        if (args.Contains("--checkpoint-report")) return (new FakeImages(), args.Contains("--local-smoke"));
        return (new OpenAiImages(), true);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        LocalGeneration.Shutdown();
        workbenchCatalogs?.Dispose();
        catgirlEngine?.Dispose();
        base.OnExit(e);
    }

    static bool Within(string path, string root)
    {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    internal static bool IsProtectedPath(string path) =>
        Within(path, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CatgirlStudio")) ||
        Within(path, ImageStore.LegacyFolder);

    static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    static byte[] Resource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("CatgirlStudio." + name)
            ?? throw new InvalidOperationException($"embedded resource {name} is missing");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    static string Decode(byte[] bytes) => Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');

    /// <summary>The window draws itself into a bitmap; the screen is never read.</summary>
    internal static void Snap(Window window, string file)
    {
        if (window.Content is not FrameworkElement root) return;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bmp = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(root);
        File.WriteAllBytes(file, Png.Encode(bmp));
    }

    /// <summary>One element of a window, on the app background, at its own size.</summary>
    internal static void Snap(FrameworkElement element, string file)
    {
        var dpi = VisualTreeHelper.GetDpi(element);
        var (w, h) = (element.ActualWidth, element.ActualHeight);
        var visual = new DrawingVisual();
        using (var g = visual.RenderOpen())
        {
            g.DrawRectangle((Brush)Current.FindResource("Surface"), null, new Rect(0, 0, w, h));
            g.DrawRectangle(new VisualBrush(element), null, new Rect(0, 0, w, h));
        }
        var bmp = new RenderTargetBitmap((int)(w * dpi.DpiScaleX), (int)(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(visual);
        File.WriteAllBytes(file, Png.Encode(bmp));
    }
}
