using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using CatgirlStudio.App.Studio;
using CatgirlStudio.App.Views;
using CatgirlStudio.Core;

namespace CatgirlStudio.App;

/// <summary>Exercises the desktop workflow with an in-memory image transport and upscaler.</summary>
internal static class StudioWorkflowSelfTest
{
    internal static async Task<int> Run(string report, PromptEngine engine, GraphDice dice, ImageStore explicitStore,
        SceneComposer composer, StudioWeightedSelection weighted)
    {
        var checks = new List<string>();
        var api = new FixtureApi();
        string? error = null;
        void Check(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException(name);
            checks.Add(name);
        }

        try
        {
            await Gallery(report, engine, explicitStore, api, Check);
            await Toolbar(report, new MainWindow(new Workbench(engine, transient: true, dice: dice), api, explicitStore, composer, weighted), Check);
        }
        catch (Exception failure) { error = failure.ToString(); }
        File.WriteAllText(report, JsonSerializer.Serialize(new
        {
            success = error is null, checks, testProviderRequests = api.Calls, providerRequests = 0, modelExecutions = 0, error
        }, new JsonSerializerOptions { WriteIndented = true }));
        return error is null ? 0 : 1;
    }

    static async Task Gallery(string report, PromptEngine engine, ImageStore explicitStore, FixtureApi api, Action<bool, string> check)
    {
        var data = Path.Combine(AppPaths.Data, "output-settings-test");
        var store = ImageStore.Open(data, null);
        var defaultFolder = store.Folder;
        var custom = Path.Combine(data, "pasta personalizada");
        Directory.CreateDirectory(Path.Combine(custom, "Manifests"));
        Directory.CreateDirectory(Path.Combine(custom, "thumbs"));
        int renders = 0;
        bool fail = false;
        var upscaling = new ImageUpscaling(store, (path, options, _) =>
        {
            Interlocked.Increment(ref renders);
            if (fail) throw new StudioException("Falha simulada do Real-ESRGAN.");
            var original = Png.Read(path);
            return Task.FromResult(FixturePng(original.Width * options.Scale, original.Height * options.Scale));
        });
        var wb = new Workbench(engine, transient: true);
        StudioPanel Panel() => new(wb, api, store, new PromptPanel(wb), upscaling);
        var panel = Panel();
        var scale = Controls<RadioButton>(panel).Single(button => button.Tag is 4);
        scale.IsChecked = true;
        Controls<ToggleButton>(panel).Single(button => button.Content as string == "TTA").IsChecked = true;
        Controls<CheckBox>(panel).Single(button => button.Content as string == "Automático").IsChecked = true;
        var reopened = Panel();
        check(reopened.Gen.AutomaticUpscale == new UpscaleOptions(4, true) && api.Calls == 0,
            "4× with TTA and automatic restores after changing only the settings");
        var automatic = Controls<CheckBox>(reopened).Single(button => button.Content as string == "Automático");
        automatic.IsChecked = false;
        reopened = Panel();
        check(reopened.Gen.AutomaticUpscale is null && Controls<RadioButton>(reopened).Single(button => button.Tag is 4).IsChecked == true &&
            Controls<ToggleButton>(reopened).Single(button => button.Content as string == "TTA").IsChecked == true,
            "automatic off restores independently of the scale and TTA");
        await reopened.Generate();
        var original = reopened.Current!;
        check(original is not null && renders == 0 && Complete(original), "a default-folder generation with automatic off saves only its original");
        check(Directory.EnumerateFiles(defaultFolder, "*.png").Count() == 1, "default folder keeps PNGs in the root");
        await reopened.UpscaleWith(3, false);
        string manualPath = store.UpscaledPath(original!, 3, false)!;
        var manual = store.Get(Path.GetFileNameWithoutExtension(manualPath))!;
        check(Complete(manual) && manual.IsUpscaled && manual.Parent == original!.Id && manual.CostUsd == 0 &&
            Png.SizeOf(File.ReadAllBytes(manual.Path)) == (36, 24), "manual upscale saves a linked three-file asset in the default folder");

        const string legacyId = "20200101-000000-legacy";
        var legacyPng = Path.Combine(custom, legacyId + ".png");
        var legacySidecar = Path.ChangeExtension(legacyPng, ".json");
        File.WriteAllBytes(legacyPng, FixturePng(12, 8));
        File.WriteAllText(legacySidecar, new JsonObject { ["id"] = legacyId, ["file"] = legacyId + ".png" }.ToJsonString());
        store.Output.Set(custom);
        var pick = Controls<Button>(reopened).Single(button => AutomationProperties.GetName(button) == "Configurar pasta de saída");
        check(pick.IsEnabled && pick.ToolTip.ToString()!.Contains(custom), "folder configuration shows the effective custom path");
        var restoredStore = ImageStore.Open(data, null);
        check(restoredStore.Folder == custom && restoredStore.Recent(10).Single().Id == legacyId &&
            File.Exists(legacySidecar), "custom preference reopens and reads the legacy manifest in place");
        check(Directory.GetDirectories(custom).Count(path => Path.GetFileName(path).Equals("manifests", StringComparison.OrdinalIgnoreCase)) == 1,
            "Windows uses the existing Manifests directory");

        Controls<RadioButton>(reopened).Single(button => button.Tag is 4).IsChecked = true;
        Controls<ToggleButton>(reopened).Single(button => button.Content as string == "TTA").IsChecked = true;
        Controls<CheckBox>(reopened).Single(button => button.Content as string == "Automático").IsChecked = true;
        var gen = reopened.Gen;
        var model = Pricing.Models.Keys.First();
        var request = Generation.New(wb.Sel.Clone(), "Offline fixture", model, "medium", n: 2);
        var successful = await gen.Run(request);
        var derivativePaths = successful.Images.Select(image => store.UpscaledPath(image, 4, true)).ToList();
        check(successful.Images.Count == 2 && derivativePaths.All(File.Exists) && renders == 3 &&
            successful.Images.All(image => Complete(image) && image.Folder == custom),
            "automatic 4× TTA processes every image returned by a single request");
        var derivative = store.Get(Path.GetFileNameWithoutExtension(derivativePaths[0]))!;
        var parent = successful.Images[0];
        check(Complete(derivative) && derivative.Parent == parent.Id && derivative.IsUpscaled &&
            Png.SizeOf(File.ReadAllBytes(derivative.Path)) == (48, 32),
            "automatic upscale saves its PNG, manifest and thumbnail with a shared basename");
        reopened.Pick(derivative);
        check(reopened.Current?.Id == derivative.Id, "the gallery selection restores an upscale and its selection");
        check(Controls<TextBlock>(reopened).Any(text => text.Text.StartsWith("Ampliação  ·  Real-ESRGAN", StringComparison.Ordinal) &&
            !text.Text.Contains("US$", StringComparison.Ordinal)), "the local upscale caption identifies Real-ESRGAN without a price");
        Arrange(reopened, 530, 810);
        App.Snap(reopened, Evidence(report, "automatic-upscale.png"));
        var reopenedDerivative = ImageStore.Open(data, null).Get(derivative.Id)!;
        var edit = await Generation.EditOf(reopenedDerivative, "Change the lighting", wb.Sel.Clone(), model, "medium");
        check(edit.Parent == parent.Id && edit.Body["size"]!.ToString() == parent.Size &&
            edit.Body["images"]![0]!["image_url"]!.ToString().EndsWith(Convert.ToBase64String(File.ReadAllBytes(parent.Path)), StringComparison.Ordinal),
            "editing a reopened upscale sends the linked original at its provider size");
        try { await upscaling.Run(derivative, new(2, false)); throw new InvalidOperationException("Upscaling a derivative should fail."); }
        catch (StudioException) { check(renders == 3, "automatic and manual expansion cannot recurse"); }
        await upscaling.Run(parent, new(4, true));
        check(renders == 3, "the same upscale reuses its existing derivative");

        fail = true;
        var unsuccessful = await gen.Run(Generation.New(wb.Sel.Clone(), "Upscale failure fixture", model, "medium"));
        check(unsuccessful.UpscaleWarning?.Contains("imagem original foi salva") == true &&
            Complete(unsuccessful.Images.Single()) && store.UpscaledPath(unsuccessful.Images.Single(), 4, true) is null,
            "an upscaler failure warns and leaves the original intact");
        fail = false;

        var queue = reopened.Batch;
        queue.Add(Enumerable.Range(0, 4).Select(i => new BatchJob
            { Axis = "repeat", Kind = "Fixture", Label = "Fixture " + i, Selection = wb.Sel.Clone(), Prompt = "Offline batch fixture" }));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.Gate = release.Task;
        queue.Start(model, "medium");
        check(queue.Count(JobState.Running) == 2 && queue.Count(JobState.Queued) == 2, "batch has running and queued jobs before switching output");
        store.Output.Set(null);
        queue.Add([new BatchJob
            { Axis = "repeat", Kind = "Fixture", Label = "Added while running", Selection = wb.Sel.Clone(), Prompt = "Offline batch fixture" }]);
        queue.Start(model, "medium");
        Controls<CheckBox>(reopened).Single(button => button.Content as string == "Automático").IsChecked = false;
        release.SetResult();
        await Until(() => !queue.Busy);
        api.Gate = null;
        check(queue.Jobs.All(job => job.State == JobState.Done && job.Image is { } image && image.Folder == custom &&
            Complete(image) && store.UpscaledPath(image, 4, true) is { } expanded && File.Exists(expanded)),
            "queued jobs and additions to an active batch retain its directory, with automatic settings taken at submission");
        check(store.Folder == defaultFolder && ImageStore.Open(data, null).Folder == defaultFolder &&
            ImageStore.Open(data, null).Get(derivative.Id)?.Path == derivative.Path &&
            store.Recent(100).All(image => image.Folder == defaultFolder),
            "restoring default survives reopening, keeps old links and scopes the current gallery");

        var missing = Path.Combine(data, "temporarily-unavailable");
        store.Output.Set(missing);
        var fallback = ImageStore.Open(data, null);
        check(fallback.Folder == defaultFolder && fallback.Output.Preferred == missing && !Directory.Exists(missing) &&
            fallback.Output.Notice?.Contains(defaultFolder) == true && pick.ToolTip.ToString()!.Contains(defaultFolder),
            "an unavailable configured folder falls back to the reported effective default");
        check(!explicitStore.Output.CanChange && explicitStore.Folder != defaultFolder && explicitStore.Recent(10).Count == 0,
            "explicit --out has separate storage and cannot be overridden by the saved preference");

        Arrange(reopened, 530, 810);
        App.Snap(reopened, Evidence(report, "output-controls.png"));
        upscaling.Stop();
    }

    static async Task Toolbar(string report, MainWindow window, Action<bool, string> check)
    {
        var wb = window.Bench;
        wb.UseGraphWeights = true;
        wb.SelectPrefab("mirror-selfie-full");
        var buttons = Controls<Button>(window).ToArray();
        var fields = buttons.Single(button => Label(button) == "Sortear campos");
        var poses = buttons.Single(button => Label(button) == "Pose aleatória");
        var npcs = buttons.Single(button => Label(button) == "NPCs");
        var scenes = buttons.Single(button => Label(button) == "Cenas 2.5");
        var lists = Controls<ListBox>(window).ToArray();
        var root = (FrameworkElement)window.Content;
        Arrange(root, 1904, 1001);
        check(DisabledShortcut(npcs) && DisabledShortcut(scenes), "NPC and scene shortcuts are visible and cannot be invoked");
        fields.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Dispatcher.Yield(DispatcherPriority.Background);
        check(!fields.IsEnabled && !poses.IsEnabled && window.IsEnabled && lists.All(list => list.IsEnabled) &&
            Controls<TextBlock>(window).Any(block => block.Text == "Sorteando…") && DisabledShortcut(npcs) && DisabledShortcut(scenes),
            "the dispatcher, poses and favorites remain enabled during the weighted field roll");
        App.Snap(window, Evidence(report, "rolling-fields.png"));
        wb.SetValue("eyeColor", "amber");
        wb.ToggleLock("eyeColor");
        var changed = wb.Sel.ToJson().ToJsonString();
        await Until(() => fields.IsEnabled);
        check(wb.Sel.ToJson().ToJsonString() == changed && wb.Locks.Contains("eyeColor") &&
            Controls<TextBlock>(window).Any(block => block.Text.StartsWith("Sorteio descartado", StringComparison.Ordinal)),
            "a field edit and lock invalidate the pending weighted result");
        poses.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Until(() => poses.IsEnabled);
        check(wb.Sel.PrefabId != "mirror-selfie-full" && wb.Sel.Values["eyeColor"] == "amber",
            "an unchanged weighted random-pose request publishes once and retains the lock");
        var stale = wb.RollFromToolbar(true);
        wb.SelectPrefab("idle");
        wb.WeightTemperature = "low";
        check(!await stale && wb.Sel.PrefabId == "idle", "changing pose or weight temperature invalidates an outstanding roll");
        wb.UseGraphWeights = false;
        check(await wb.RollFromToolbar(false) && wb.Locks.Contains("eyeColor"), "the unweighted toolbar path also works");
        check(DisabledShortcut(npcs) && DisabledShortcut(scenes), "both shortcuts stay disabled after rolls and state changes");
        Arrange(root, 1904, 1001);
        App.Snap(window, Evidence(report, "rolling-final.png"));
    }

    static bool Complete(StoredImage image) => File.Exists(image.Path) &&
        File.Exists(Path.Combine(image.Folder, "manifests", image.Id + ".json")) &&
        File.Exists(Path.Combine(image.Folder, "thumbs", image.Id + ".png"));

    static bool DisabledShortcut(Button button)
    {
        if (button.IsEnabled || button.Visibility != Visibility.Visible || button.ActualWidth <= 0) return false;
        var peer = new ButtonAutomationPeer(button);
        try { ((IInvokeProvider)peer).Invoke(); return false; }
        catch (ElementNotEnabledException) { return true; }
    }

    static string? Label(Button button) =>
        button.Content is Panel { Children: [_, TextBlock text] } ? text.Text : button.Content as string;

    static IEnumerable<T> Controls<T>(DependencyObject root) =>
        CheckpointTest.Descendants(root).OfType<T>();

    static string Evidence(string report, string name) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report))!, name);

    static void Arrange(FrameworkElement root, double width, double height)
    {
        var size = new Size(width, height);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
    }

    static async Task Until(Func<bool> done)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!done()) await Task.Delay(30, limit.Token);
    }

    static byte[] FixturePng(int width, int height) =>
        Png.Encode(new Pixels(Enumerable.Repeat((byte)220, width * height * 4).ToArray(), width, height));

    sealed class FixtureApi : IImageApi
    {
        public bool Fake => true;
        public bool HasKey => true;
        public int Calls { get; private set; }
        public Task? Gate { get; set; }

        public async Task<ApiResult> PostAsync(string endpoint, JsonObject body, CancellationToken ct)
        {
            Calls++;
            if (Gate is { } gate) await gate.WaitAsync(ct);
            var count = body["n"]?.GetValue<int>() ?? 1;
            return new ApiResult(Enumerable.Range(0, count).Select(_ => FixturePng(12, 8)).ToList(), null, "fixture");
        }
    }
}
