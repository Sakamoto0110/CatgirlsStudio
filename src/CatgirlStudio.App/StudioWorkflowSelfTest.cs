using System.Diagnostics;
using System.Globalization;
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
            await SeedControls(report, engine, api, Check);
            LocalAdapters(report, engine, Check);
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
        Directory.CreateDirectory(Path.Combine(custom, "sunburst", "Manifests"));
        check(Directory.GetDirectories(defaultFolder).Length == 0, "opening the default library creates no model or sidecar directories");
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
        check(original!.Folder == Path.Combine(defaultFolder, "Sunburst") && !Directory.EnumerateFiles(defaultFolder, "*.png").Any() &&
            Directory.GetDirectories(defaultFolder).Length == 1 && !Directory.Exists(Path.Combine(original.Folder, "upscaled")),
            "the default library creates only the requested model folder and defers upscaled until needed");
        await reopened.UpscaleWith(3, false);
        string manualPath = store.UpscaledPath(original!, 3, false)!;
        var manual = store.Get(Path.GetFileNameWithoutExtension(manualPath))!;
        check(Complete(manual) && manual.IsUpscaled && manual.Parent == original.Id && manual.CostUsd == 0 &&
            manual.Folder == Path.Combine(original.Folder, "upscaled") && manual.MetadataFolder == original.Folder &&
            Png.SizeOf(File.ReadAllBytes(manual.Path)) == (36, 24), "manual upscale saves a linked three-file asset in the default folder");

        const string legacyId = "20200101-000000-legacy";
        var legacyPng = Path.Combine(custom, legacyId + ".png");
        var legacySidecar = Path.ChangeExtension(legacyPng, ".json");
        File.WriteAllBytes(legacyPng, FixturePng(12, 8));
        var legacyMeta = new JsonObject { ["id"] = legacyId, ["file"] = legacyId + ".png", ["model"] = "local:pony" }.ToJsonString();
        File.WriteAllText(legacySidecar, legacyMeta);
        var legacyScale = Path.Combine(custom, "2x");
        Directory.CreateDirectory(legacyScale);
        var legacyScalePng = Path.Combine(legacyScale, legacyId + ".png");
        File.WriteAllBytes(legacyScalePng, FixturePng(24, 16));
        const string flatDerivativeId = legacyId + "-up-4x";
        var flatDerivative = Path.Combine(custom, flatDerivativeId + ".png");
        File.WriteAllBytes(flatDerivative, FixturePng(48, 32));
        File.WriteAllText(Path.Combine(custom, "Manifests", flatDerivativeId + ".json"), new JsonObject
        {
            ["id"] = flatDerivativeId, ["file"] = flatDerivativeId + ".png", ["model"] = "local:pony", ["kind"] = "upscale", ["parent"] = legacyId
        }.ToJsonString());
        store.Output.Set(custom);
        var pick = Controls<Button>(reopened).Single(button => AutomationProperties.GetName(button) == "Configurar pasta de saída");
        check(pick.IsEnabled && pick.ToolTip.ToString()!.Contains(custom), "folder configuration shows the effective custom path");
        var restoredStore = ImageStore.Open(data, null);
        var oldOriginal = restoredStore.Get(legacyId)!;
        check(restoredStore.Folder == custom && restoredStore.Recent(10).Select(image => image.Id).ToHashSet().SetEquals([legacyId, flatDerivativeId]) &&
            oldOriginal.Path == legacyPng && ImageStore.InputOf(restoredStore.Get(flatDerivativeId)!).Path == legacyPng,
            "custom preference reopens legacy root-level sidecars and flat derivatives in place");
        check(restoredStore.UpscaledPath(oldOriginal, 2, false) == legacyScalePng && restoredStore.UpscaledPath(oldOriginal, 4, false) == flatDerivative,
            "existing legacy upscale variants are found in both previous layouts");
        var fromFlatOriginal = store.SaveUpscaled(oldOriginal, new(3, false), FixturePng(36, 24));
        var reopenedFlat = ImageStore.Open(data, null).Get(Path.GetFileNameWithoutExtension(fromFlatOriginal))!;
        check(reopenedFlat.Folder == Path.Combine(custom, "Pony", "upscaled") && Complete(reopenedFlat) &&
            ImageStore.InputOf(reopenedFlat).Path == legacyPng && File.ReadAllText(legacySidecar) == legacyMeta,
            "a new upscale from a legacy image uses its model folder and resolves its unmoved parent");

        Controls<RadioButton>(reopened).Single(button => button.Tag is 4).IsChecked = true;
        Controls<ToggleButton>(reopened).Single(button => button.Content as string == "TTA").IsChecked = true;
        Controls<CheckBox>(reopened).Single(button => button.Content as string == "Automático").IsChecked = true;
        var gen = reopened.Gen;
        var model = Pricing.Models.Keys.First();
        var request = Generation.New(wb.Sel.Clone(), "Offline fixture", model, "medium", n: 2);
        var successful = await gen.Run(request);
        var derivativePaths = successful.Images.Select(image => store.UpscaledPath(image, 4, true)).ToList();
        check(successful.Images.Count == 2 && derivativePaths.All(File.Exists) && renders == 3 &&
            successful.Images.All(image => Complete(image) && image.Folder == Path.Combine(custom, "Sunburst")),
            "automatic 4× TTA processes every image returned by a single request");
        var sunburstFolder = Directory.GetDirectories(custom).Single(path => Path.GetFileName(path).Equals("Sunburst", StringComparison.OrdinalIgnoreCase));
        check(Path.GetFileName(sunburstFolder) == "sunburst" && Directory.GetDirectories(sunburstFolder).Any(path => Path.GetFileName(path) == "Manifests"),
            "generation reuses the existing model directory and Manifests casing");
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
        var shell = new List<ProcessStartInfo>();
        var reopenedGalleryStore = ImageStore.Open(data, null);
        var reopenedGallery = new StudioPanel(wb, api, reopenedGalleryStore, new PromptPanel(wb), upscaling, shell.Add);
        var reopenedDerivative = reopenedGallery.Current!;
        check(reopenedDerivative?.Path == derivative.Path && reopenedGalleryStore.ThumbPath(reopenedDerivative!) ==
            Path.Combine(derivative.MetadataFolder, "thumbs", derivative.FileName) &&
            reopenedGalleryStore.Recent(100).Any(image => image.Id == legacyId),
            "reopening restores the selected derivative and finds its shared thumbnail alongside the legacy gallery");
        foreach (var asset in new[] { reopenedDerivative!, oldOriginal })
        {
            reopenedGallery.Pick(asset);
            Controls<Button>(reopenedGallery).Single(button => Label(button) == "Abrir").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Controls<Button>(reopenedGallery).Single(button => Label(button) == "Mostrar na pasta").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        check(shell.Count == 4 && shell[0].FileName == derivative.Path && shell[0].UseShellExecute &&
            shell[1].FileName == "explorer.exe" && shell[1].Arguments == $"/select,\"{derivative.Path}\"" &&
            shell[2].FileName == legacyPng && shell[3].Arguments == $"/select,\"{legacyPng}\"",
            "Open and Show in folder target the stored paths without launching a file viewer or Explorer");
        var edit = await Generation.EditOf(reopenedDerivative!, "Change the lighting", wb.Sel.Clone(), model, "medium");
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
        check(queue.Jobs.All(job => job.State == JobState.Done && job.Image is { } image && image.OutputRoot == custom &&
            Complete(image) && store.UpscaledPath(image, 4, true) is { } expanded && File.Exists(expanded)),
            "queued jobs and additions to an active batch retain its directory, with automatic settings taken at submission");
        check(store.Folder == defaultFolder && ImageStore.Open(data, null).Folder == defaultFolder &&
            ImageStore.Open(data, null).Get(derivative.Id)?.Path == derivative.Path &&
            store.Recent(100).All(image => image.OutputRoot == defaultFolder),
            "restoring default survives reopening, keeps old links and scopes the current gallery");

        var missing = Path.Combine(data, "temporarily-unavailable");
        store.Output.Set(missing);
        var fallback = ImageStore.Open(data, null);
        check(fallback.Folder == defaultFolder && fallback.Output.Preferred == missing && !Directory.Exists(missing) &&
            fallback.Output.Notice?.Contains(defaultFolder) == true && pick.ToolTip.ToString()!.Contains(defaultFolder),
            "an unavailable configured folder falls back to the reported effective default");
        var fallbackImage = (await new Generation(api, fallback).Run(request)).Images[0];
        check(fallbackImage.Folder == Path.Combine(defaultFolder, "Sunburst") && Complete(fallbackImage),
            "generation in the AppData-style fallback uses the same model layout");
        check(!explicitStore.Output.CanChange && explicitStore.Folder != defaultFolder && explicitStore.Recent(10).Count == 0,
            "explicit --out has separate storage and cannot be overridden by the saved preference");

        Arrange(reopened, 530, 810);
        App.Snap(reopened, Evidence(report, "output-controls.png"));
        upscaling.Stop();
    }

    static async Task SeedControls(string report, PromptEngine engine, FixtureApi api, Action<bool, string> check)
    {
        var store = new ImageStore(Path.Combine(AppPaths.Data, "seed-test"));
        var wb = new Workbench(engine, transient: true);
        wb.SetValue("background", "white");
        wb.SetValue("format", "square");
        var prompt = new PromptPanel(wb);
        var panel = new StudioPanel(wb, api, store, prompt);
        var provider = Named<ComboBox>(panel, "Provedor de imagens");
        var localModel = Named<ComboBox>(panel, "Modelo da GPU local");
        var count = Named<ComboBox>(panel, "Quantidade de imagens");
        var quality = Named<ComboBox>(panel, "Qualidade OpenAI");
        var seed = Named<TextBox>(panel, "Seed da GPU local");
        var seedLock = Named<ToggleButton>(panel, "Travar seed");
        var dice = Named<Button>(panel, "Sortear seed");
        void Select(ComboBox combo, string key) => Ui.Select(combo, item => item is KeyValuePair<string, string> pair && pair.Key == key);
        var cloudCalls = api.Calls;
        Select(provider, "local");
        if (localModel.Items.Count == 0) throw new InvalidOperationException("The offline fixture requires a selectable local model.");
        seedLock.IsChecked = false;
        seed.Text = "0";
        dice.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        check(ulong.TryParse(seed.Text, out var rolled) && rolled != 0 && panel.Gen.FixedLocalSeed is null,
            "the dice fills the seed field while an unlocked request continues to choose a seed per image");
        seed.Text = "0";
        seedLock.IsChecked = true;
        seed.Text = "18446744073709551616";
        check(panel.ProviderIssue is not null && !Controls<Button>(panel).Single(button => Label(button) == "Gerar imagem").IsEnabled,
            "out-of-range locked values block local generation");
        seed.Text = "0";
        Ui.Select(count, item => item is 2);
        await panel.Generate();
        var locked = store.Recent(10);
        check(locked.Count == 2 && locked.All(image => image.LocalSeed == 0 && image.Meta["seed"]?.GetValue<ulong>() == 0),
            "locked zero is recorded for every image in a multi-image local request");
        var original = panel.Current!;
        wb.SetValue("eyeColor", wb.Sel.Values.GetValueOrDefault("eyeColor") == "amber" ? "blue" : "amber");
        prompt.TypeEdit("Change the eye color.");
        await panel.ApplyEdit();
        check(panel.Current is { Kind: "edit", LocalSeed: 0 } edited && edited.Parent == original.Id,
            "quick edit captures locked zero and links the original");

        BatchJob Job(StoredImage? source = null, bool reference = false) => new()
        {
            Axis = "repeat", Kind = "Fixture", Label = "Seed", Selection = wb.Sel.Clone(), Prompt = "Offline seed fixture",
            Source = source, UsesReference = reference
        };
        panel.Batch.Add([Job(), Job(original), Job(original, reference: true)]);
        panel.Batch.Start(panel.Model, panel.Quality);
        seedLock.IsChecked = false;
        await Until(() => !panel.Batch.Busy);
        check(panel.Batch.Jobs.All(job => job.State == JobState.Done && job.Image?.LocalSeed == 0) &&
            panel.Batch.Jobs.Select(job => job.Image!.Kind).SequenceEqual(["generate", "edit", "reference"]),
            "batch generation, edit and reference retain the submitted seed after unlocking during the batch");
        panel.Batch.Clear();
        panel.Batch.Add([Job(), Job(), Job()]);
        panel.Batch.Start(panel.Model, panel.Quality);
        await Until(() => !panel.Batch.Busy);
        var batchSeeds = panel.Batch.Jobs.Select(job => job.Image?.LocalSeed).ToArray();
        check(batchSeeds.All(value => value.HasValue) && batchSeeds.Distinct().Count() == 3,
            "unlocked batch jobs record separate random seeds");
        var beforeUnlocked = store.Recent(100).Select(image => image.Id).ToHashSet();
        await panel.Generate();
        var unlocked = store.Recent(100).Where(image => !beforeUnlocked.Contains(image.Id)).ToList();
        check(unlocked.Count == 2 && unlocked.All(image => image.LocalSeed.HasValue) && unlocked.Select(image => image.LocalSeed).Distinct().Count() == 2 &&
            api.Calls == cloudCalls, "unlocked multi-image requests draw one seed per image without calling the cloud provider");

        const string legacyId = "20200101-000000-seed";
        var legacyPng = Path.Combine(store.Folder, legacyId + ".png");
        var longSeed = ulong.MaxValue.ToString(CultureInfo.InvariantCulture);
        File.WriteAllBytes(legacyPng, FixturePng(12, 8));
        File.WriteAllText(Path.ChangeExtension(legacyPng, ".json"), new JsonObject
        {
            ["id"] = legacyId, ["file"] = legacyId + ".png", ["model"] = panel.Model, ["seed"] = 19,
            ["localGeneration"] = new JsonObject { ["seed"] = ulong.MaxValue }
        }.ToJsonString());
        panel.Pick(store.Get(legacyId)!);
        Controls<Button>(panel).Single(button => Label(button) == "Usar seed").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var reopened = new StudioPanel(wb, api, new ImageStore(store.Folder), new PromptPanel(wb));
        var reopenedSeed = Named<TextBox>(reopened, "Seed da GPU local");
        check(reopenedSeed.Text == longSeed && reopenedSeed.ToolTip?.ToString()?.Contains(longSeed) == true &&
            Named<ToggleButton>(reopened, "Travar seed").IsChecked == true && reopened.Gen.FixedLocalSeed == ulong.MaxValue && reopened.Current?.Id == legacyId,
            "gallery reuse reads the effective legacy sampler seed and restores its full value and lock after reopening");
        Arrange(reopened, 300, 510);
        App.Snap(reopened, Evidence(report, "seed-controls.png"));

        using var profile = JsonDocument.Parse("""
            {"key":"pony","file":"fixture.safetensors","vae":null,"clip_skip":null,"sha256":"fixture",
             "settings":{"width":1024,"height":1024,"steps":20,"cfg":7,"sampler":"euler","scheduler":"normal"}}
            """);
        var localRequest = Generation.New(wb.Sel.Clone(), "Fixture", panel.Model, panel.Quality);
        foreach (var value in new[] { 0UL, ulong.MaxValue })
        {
            var graph = LocalWorkflow.Build(profile.RootElement, localRequest, null, value, out var receipt);
            check(graph["7"]?["inputs"]?["seed"]?.GetValue<ulong>() == value && receipt["seed"]?.GetValue<ulong>() == value,
                $"the offline ComfyUI graph and receipt preserve the exact numeric seed {value}");
        }

        foreach (var (model, folder) in new[] { ("local:noobai", "NoobAI"), ("local:pony", "Pony"), ("local:sdxl", "SDXL"),
            ("local:sd15", "SD15"), ("local:illustrious", "Illustrious"), ("local:realvis", "RealisticVision") })
        {
            var image = store.Save(FixturePng(12, 8), new JsonObject { ["model"] = model }, null);
            check(image.Folder == Path.Combine(store.Folder, folder) && Complete(image) && store.Get(image.Id)?.Path == image.Path,
                $"{model} saves and reopens in {folder}");
        }
        Select(provider, "openai");
        Select(Named<ComboBox>(panel, "Modelo OpenAI"), "gpt-image-2.6-flare");
        Ui.Select(quality, item => item as string == "xhigh");
        await panel.Generate();
        var flare = panel.Current!;
        check(api.Calls == cloudCalls + 1 && api.LastBody?["quality"]?.GetValue<string>() == "xhigh" &&
            api.LastBody?["model"]?.GetValue<string>() == "gpt-image-2.6-flare" && api.LastBody?["n"]?.GetValue<int>() == 2 &&
            api.LastBody?.ContainsKey("seed") == false && flare.Meta.ContainsKey("seed") == false,
            "OpenAI retains its quality, count and payload shape with a saved local seed");
        var flareUpscale = store.SaveUpscaled(flare, new(2, false), FixturePng(24, 16));
        var flareReopened = new ImageStore(store.Folder).Get(Path.GetFileNameWithoutExtension(flareUpscale))!;
        check(flare.Folder == Path.Combine(store.Folder, "Flare") && flareReopened.Folder == Path.Combine(flare.Folder, "upscaled") &&
            Complete(flareReopened) && ImageStore.InputOf(flareReopened).Path == flare.Path,
            "Flare originals and derivatives use the Flare model folder and reopen with the original linked");
    }

    // Every model adapter keeps each choice: a word of the selection's fields reaches the positive or
    // the negative conditioning, except the cloud-only instructions, the dimensions and the scaffolding.
    static void LocalAdapters(string report, PromptEngine engine, Action<bool, string> check)
    {
        var samples = new JsonObject();
        LocalWorkflow.Configure(engine);
        var selection = engine.DefaultSelection();
        foreach (var (name, value) in new[] { ("format", "fhd"), ("eyeShape", "droopy"), ("vibe", "cozy"), ("faceMark", "freckles"), ("height", "petite") })
            check(engine.Normalize(name, value, selection), $"adapter fixture accepts {name} {value}");
        var prompt = engine.Build(selection).Text;
        check(prompt.Contains("(16:9)") && prompt.Contains("(tareme)") && prompt.Contains("not sensual"),
            "the adapter fixture holds a ratio, a parenthesized term and a negation");
        var fields = engine.Fields(selection);
        string Sources(IEnumerable<PromptField> list) => string.Join(" ", list.Select(f => f.Text));
        check(fields.Count > 8 && fields.Any(f => f.Key == "character" && f.Parts.Any(p => p.Key == "hairColor" && p.OptionId is not null)) &&
            fields.Any(f => f.Key == "outfitSentence" && f.Parts.Any(p => p.Parts.Count > 0)),
            "the prompt engine exposes its fields with the parts of each block and the chosen options");
        var ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the", "and", "with", "her", "she", "wears", "are", "has", "its", "for", "from", "into", "this", "that",
            "not", "never", "without", "avoid", "but", "look", "mood", "create", "camera",
            // the cloud-only instruction in the rules field
            "completely", "new", "original", "image", "reuse", "copy", "any", "previous"
        };
        HashSet<string> Words(string text) => System.Text.RegularExpressions.Regex.Matches(text, "[A-Za-z]{3,}")
            .Select(m => m.Value.ToLowerInvariant()).Where(w => !ignored.Contains(w)).ToHashSet();
        var wanted = Words(System.Text.RegularExpressions.Regex.Replace(Sources(fields), @"\d{3,4}x\d{3,4}", ""));

        foreach (var family in new[] { "pony", "noobai", "illustrious", "sdxl", "sd15", "realvis" })
        {
            using var profile = JsonDocument.Parse($$$"""
                {"key":"{{{family}}}","file":"fixture.safetensors","vae":null,"clip_skip":null,"sha256":"fixture",
                 "settings":{"width":1024,"height":1024,"steps":20,"cfg":7,"sampler":"euler","scheduler":"normal"}}
                """);
            var request = Generation.New(selection.Clone(), prompt, "local:" + family, "medium");
            var graph = LocalWorkflow.Build(profile.RootElement, request, null, 1, out var receipt);
            var texts = graph.Select(node => node.Value!).Where(node => node["class_type"]!.GetValue<string>() == "CLIPTextEncode")
                .Select(node => node["inputs"]!["text"]!.GetValue<string>()).ToList();
            var chunks = receipt["positiveChunks"]!.AsArray().Select(c => c!.GetValue<string>()).ToList();
            var negative = receipt["negative"]!.GetValue<string>();
            var tags = family is "pony" or "noobai" or "illustrious";
            check(!texts.Any(t => System.Text.RegularExpressions.Regex.IsMatch(t, @"(?<!\\)\((?:[^()\\]|\\.)*:(?:[^()\\]|\\.)*(?<!\\)\)")),
                $"{family}: no parenthesized text reaches ComfyUI as a weight");
            var missing = wanted.Except(Words(string.Join(" ", chunks) + " " + negative)).ToList();
            check(missing.Count == 0, $"{family}: every word of the selection reaches the conditioning" +
                (missing.Count > 0 ? " (missing " + string.Join(", ", missing.Take(10)) + ")" : ""));
            var concats = graph.Count(node => node.Value!["class_type"]!.GetValue<string>() == "ConditioningConcat");
            var positive = graph["7"]!["inputs"]!["positive"]!.AsArray()[0]!.GetValue<string>();
            check(chunks.Count >= 3 && concats == chunks.Count - 1 && positive == (concats == 0 ? "3" : $"3{concats}"),
                $"{family}: {chunks.Count} chunks are encoded separately and joined in order");
            check(chunks.All(c => LocalPromptAdapters.Tokens(c) <= LocalPromptAdapters.WindowTokens || !c.Contains(", ")),
                $"{family}: every chunk fits one CLIP window (largest {chunks.Max(LocalPromptAdapters.Tokens)} estimated tokens)");
            var joined = string.Join(" ", chunks);
            check(!System.Text.RegularExpressions.Regex.IsMatch(joined, @"\bthe camera\b") && joined.Contains("viewed from slightly above") &&
                (tags ? joined.Contains(", tareme") : joined.Contains(@"\(tareme\)")),
                $"{family}: the viewpoint is not a camera and the aside is {(tags ? "a tag" : "escaped")}");
            check(negative.Contains("sensual") && negative.Contains("watermark") && !string.Join(" ", chunks).Contains("not sensual"),
                $"{family}: negated phrases move to the negative conditioning");
            check(tags == chunks[0].Contains("1girl") &&
                (family != "pony" || chunks[0].StartsWith("score_9, score_8_up, score_7_up, score_6_up, score_5_up, score_4_up")) &&
                (family != "noobai" || chunks[0].Contains("absurdres")) && (tags || !chunks[0].Contains("masterpiece")),
                $"{family}: the first chunk carries the {(tags ? "quality and subject tags" : "subject in prose")}");
            check(receipt["prompt"]?["adapter"]?.GetValue<string>() == (tags ? "tags" : "prose") &&
                receipt["prompt"]!["fields"]!.AsArray().Count > 10, $"{family}: the sidecar records what each field became");
            samples[family] = new JsonObject
            {
                ["chunks"] = receipt["positiveChunks"]!.DeepClone(), ["negative"] = negative, ["trace"] = receipt["prompt"]!.DeepClone()
            };
        }
        samples["source"] = prompt;
        File.WriteAllText(Evidence(report, "prompt-adapters.json"), samples.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

        // Sixty selections rolled by the engine's own rules, through every family. The windows are
        // written out so the real CLIP tokenizer can count them (prompt-adapter-windows.txt).
        var random = new Random(20261207);
        var windows = new List<string>();
        var failures = new List<string>();
        var families = new[] { "pony", "noobai", "illustrious", "sdxl", "sd15", "realvis" };
        for (var roll = 0; roll < 60; roll++)
        {
            var rolled = engine.SelectionRules.RollPose(engine.DefaultSelection(), [], random);
            foreach (var name in engine.Catalog.Vars.Keys)
                rolled = engine.SelectionRules.Roll(rolled, name, [], random, transient: true,
                    rollOutfit: (engine.Provider as OutfitEngine)!.Randomize) ?? rolled;
            var text = engine.Build(rolled).Text;
            var rolledFields = engine.Fields(rolled);
            var expected = Words(System.Text.RegularExpressions.Regex.Replace(Sources(rolledFields), @"\d{3,4}x\d{3,4}", ""));
            foreach (var family in families)
            {
                var adapted = LocalPromptAdapters.Adapt(family, new PromptAdapterInput(text, Fields: rolledFields));
                var lost = expected.Except(Words(string.Join(" ", adapted.Chunks!) + " " + adapted.Negative)).ToList();
                if (lost.Count > 0) failures.Add($"{roll}/{family} lost {string.Join(", ", lost.Take(6))}");
                foreach (var chunk in adapted.Chunks!)
                {
                    if (System.Text.RegularExpressions.Regex.IsMatch(chunk, @"(?<!\\)\((?:[^()\\]|\\.)*:(?:[^()\\]|\\.)*(?<!\\)\)"))
                        failures.Add($"{roll}/{family} weight-like text: {chunk}");
                    if (LocalPromptAdapters.Tokens(chunk) > LocalPromptAdapters.WindowTokens && chunk.Contains(", "))
                        failures.Add($"{roll}/{family} window of {LocalPromptAdapters.Tokens(chunk)} tokens");
                    if (System.Text.RegularExpressions.Regex.IsMatch(chunk, @"\bthe camera\b"))
                        failures.Add($"{roll}/{family} camera as an object: {chunk}");
                    windows.Add(chunk);
                }
            }
        }
        File.WriteAllLines(Evidence(report, "prompt-adapter-windows.txt"), windows);
        File.WriteAllLines(Evidence(report, "prompt-adapter-failures.txt"), failures);
        check(failures.Count == 0, $"60 rolled selections keep every word, escape every ratio and fit their windows in all families" +
            (failures.Count > 0 ? $" ({failures.Count} failures, first: {failures[0]})" : ""));

        var manual = LocalPromptAdapters.Adapt("pony", new PromptAdapterInput("x", "a wide (16:9) frame, (red ribbon:1.2)"));
        check(manual.Positive.Contains(@"\(16:9\)") && manual.Positive.Contains("(red ribbon:1.2)") && manual.Positive.StartsWith("score_9"),
            "a hand edit keeps real weights and escapes a ratio");
        var scene = LocalPromptAdapters.Adapt("noobai", new PromptAdapterInput(
            "Scene\nFormat: Create a horizontal anime illustration, 1920x1080 (16:9).\n\nParticipant 1\nAn adult cat-girl, not sensual.", null, 2));
        check(scene.Positive.Contains("2girls") && !scene.Positive.Contains("(16:9)") && scene.Negative!.Contains("sensual"),
            "composed scene text is adapted with pair tags, no ratio weight and moved negations");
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
        File.Exists(Path.Combine(image.MetadataFolder, "manifests", image.Id + ".json")) &&
        File.Exists(Path.Combine(image.MetadataFolder, "thumbs", image.Id + ".png"));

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

    static T Named<T>(DependencyObject root, string name) where T : DependencyObject =>
        Controls<T>(root).Single(control => AutomationProperties.GetName(control) == name);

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
        public JsonObject? LastBody { get; private set; }

        public async Task<ApiResult> PostAsync(string endpoint, JsonObject body, CancellationToken ct)
        {
            Calls++;
            LastBody = body.DeepClone().AsObject();
            if (Gate is { } gate) await gate.WaitAsync(ct);
            var count = body["n"]?.GetValue<int>() ?? 1;
            return new ApiResult(Enumerable.Range(0, count).Select(_ => FixturePng(12, 8)).ToList(), null, "fixture");
        }
    }
}
