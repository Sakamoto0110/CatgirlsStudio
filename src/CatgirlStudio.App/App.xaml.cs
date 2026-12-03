using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CatgirlStudio.App.Studio;
using CatgirlStudio.App.Theme;
using CatgirlStudio.Core;

namespace CatgirlStudio.App;

/// <summary>Where the app keeps its state (selection, favorites, studio settings).</summary>
internal static class AppPaths
{
    public static string Data { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CatgirlStudio-2.5");
}

/// <summary>
///   CatgirlStudio.exe                    the app
///   --fake                               test mode: images are drawn locally, nothing is charged
///   --out DIR                            save images in an explicit experimental folder
///   --data DIR                           keep experimental state outside the default CatgirlStudio-2.5 folder
///   --live                               explicitly enable the production image transport
///   --accent #RRGGBB                     try another accent color (the default is in Theme.xaml)
///   --screenshot FILE                    save a picture of the window once it is shown, then quit
///   --fake --selftest FILE               walk the main flow and write what happened to FILE (+ FILE.png)
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        System.Diagnostics.Debug.WriteLine("Starting CatGirlStudio.");
        var args = e.Args;
        if (Arg(args, "--data") is { } data) AppPaths.Data = Path.GetFullPath(data);
        ThemeColors.Apply(Resources, Arg(args, "--accent"));

        var files = new[] { "catalog.json", "outfits.json", "prefabs.json", "scene25.json" }
            .ToDictionary(file => file, Resource);
        var catalog = Catalog.Load(Decode(files["catalog.json"]), Decode(files["prefabs.json"]));
        var outfit = new OutfitEngine(catalog, Decode(files["outfits.json"]));
        var engine = new PromptEngine(catalog, outfit);
        var shared = SceneCatalog.Load(files["scene25.json"], catalog);
        var reference = SceneCatalog.Reference(files.ToDictionary(
            item => item.Key, item => Convert.ToHexStringLower(SHA256.HashData(item.Value))));
        var composer = new SceneComposer(new SceneSelections(engine), shared, reference);
        IImageApi api = args.Contains("--live") && !args.Contains("--fake") ? new OpenAiImages() : new FakeImages();
        var output = Path.GetFullPath(Arg(args, "--out") ?? Path.Combine(AppPaths.Data, "images"));
        var stableData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CatgirlStudio");
        if (Within(AppPaths.Data, stableData) || Within(output, stableData) ||
            Within(AppPaths.Data, ImageStore.DefaultFolder) || Within(output, ImageStore.DefaultFolder))
            throw new InvalidOperationException("Use experimental paths outside the stable Studio folders.");
        var window = new MainWindow(new Workbench(engine), api, new ImageStore(output), composer);
        MainWindow = window;
        // the batch window only hides when closed, so the app ends with the main window
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        if (Arg(args, "--screenshot") is { } shot)
            window.ContentRendered += async (_, _) => { await Task.Delay(800); Snap(window, shot); window.Close(); };
        if (Arg(args, "--selftest") is { } report && api.Fake)
            window.ContentRendered += async (_, _) => await SelfTest.Run(window, report);
        if (args.Contains("--scenes"))
            window.ContentRendered += (_, _) => window.ShowScenes();
        window.Show();
    }

    static bool Within(string path, string root)
    {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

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
