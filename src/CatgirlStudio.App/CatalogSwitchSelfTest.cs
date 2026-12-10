using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CatgirlStudio.App.Studio;
using CatgirlStudio.App.Views;
using CatgirlStudio.Core;

namespace CatgirlStudio.App;

internal static class CatalogSwitchSelfTest
{
    internal static async Task<int> Run(string report, Func<WorkbenchCatalogs, MainWindow> create,
        WorkbenchCatalogs catalogs, ImageStore store, Func<string, byte[]> resource,
        Func<Func<string, byte[]>, WorkbenchCatalogs> withResource)
    {
        var checks = new List<string>();
        var switches = new List<string>();
        string? error = null;
        void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
            checks.Add(label);
        }

        try
        {
            var window = create(catalogs);
            var wb = window.Bench;
            var root = (FrameworkElement)window.Content;
            void Snapshot(string version)
            {
                root.Measure(new Size(1584, 880));
                root.Arrange(new Rect(0, 0, 1584, 880));
                root.UpdateLayout();
                App.Snap(window, Path.Combine(Path.GetDirectoryName(report)!, $"catalog-{version}.png"));
            }

            Check(wb.CatalogVersion == "2.5" && ChosenVersion(window) == "2.5", "default version and selector are 2.5");
            Check(window.CatalogPicker.IsEnabled && AutomationProperties.GetName(window.CatalogPicker) == "Catálogo",
                "selector is accessible");
            Check(Find<Button>(window).Single(button => button.Content is Panel { Children: [_, TextBlock { Text: "NPCs" }] }).IsEnabled == false &&
                Find<Button>(window).Single(button => Equals(button.Content, "Cenas 2.5")).IsEnabled == false,
                "NPCs and Cenas 2.5 shortcuts are disabled");

            wb.UseGraphWeights = true;
            var weightChip = Find<ToggleButton>(window).Single(button => Equals(button.Content, "Usar pesos v4"));
            var temperature = Find<ComboBox>(window).Single(combo =>
                AutomationProperties.GetName(combo) == "Temperatura do sorteio com pesos");
            Snapshot("2.5");
            Check(window.CatalogPicker.Items.OfType<ComboBoxItem>().Select(item => item.Content)
                .SequenceEqual(["v1", "v2", "v2.5"]), "selector labels show v1, v2 and v2.5");
            Check(new[] { window.CatalogPicker, temperature }.All(combo =>
                Math.Abs(combo.ActualHeight - weightChip.ActualHeight) < 1 &&
                Math.Abs(combo.TranslatePoint(new Point(), root).Y - weightChip.TranslatePoint(new Point(), root).Y) < 1),
                "weight toggle and both comboboxes share a top edge and height");
            foreach (var (from, to) in new[] { ("2.5", "2"), ("2", "1"), ("1", "2.5"),
                         ("2.5", "1"), ("1", "2"), ("2", "2.5") })
            {
                Check(wb.CatalogVersion == from, $"start in catalog {from}");
                wb.Reset();
                wb.SelectPrefab("idle");
                wb.SetValue("hairColor", "#abcdef");
                wb.SetValue("expression", PromptEngine.Custom);
                wb.SetCustom("expression", "a precise offline expression fixture");
                wb.SetOutfit("outfit.mode", "pieces");
                wb.SetOutfit("outfit.top.color", "#32557F");
                wb.Lock(["hairColor", "expression", "outfit", "pose"]);
                wb.SetValue("background", from == "1" ? "cafe" : "exp2-beach-cabana");
                wb.ToggleLock("background");
                if (from != "1")
                {
                    wb.SetValue("sceneLighting", "exp2-light-golden");
                    wb.ToggleOption("beachProps", wb.Catalog.Vars["beachProps"].Find("exp2-prop-parasol")!);
                    wb.ToggleLock("sceneLighting");
                    wb.ToggleLock("beachProps");
                }
                if (from == "2.5")
                {
                    wb.SetValue("bustSize", "large");
                    wb.ToggleLock("bustSize");
                }

                wb.MarkSent();
                wb.EditPrompt("A hand-edited source prompt.");
                var previousControl = window.Sheet.ComboFor("background");
                var previousCatalog = wb.Catalog;
                var destination = $"{from} to {to}";
                await Select(window, to);
                Check(wb.CatalogVersion == to && ChosenVersion(window) == to, destination);
                switches.Add(destination);
                Check(wb.Sel.PrefabId == "idle" && wb.Sel.Values["hairColor"] == "#ABCDEF" &&
                    wb.Sel.Values["expression"] == PromptEngine.Custom && wb.Sel.Custom["expression"] == "a precise offline expression fixture" &&
                    wb.Sel.Values["outfit.mode"] == "pieces" && wb.Sel.Values["outfit.top.color"] == "#32557F" &&
                    new[] { "hairColor", "expression", "outfit", "pose" }.All(wb.Locks.Contains),
                    $"{destination}: compatible IDs, custom text, color, outfit and locks");
                Check(wb.ManualPrompt is null && wb.Baseline is null && wb.PromptText == wb.Engine.Build(wb.Sel).Text &&
                    wb.PromptText.Contains("a precise offline expression fixture") && !wb.PromptText.Contains("{{"),
                    $"{destination}: regenerated prompt and reset edit baseline");
                Check(previousControl is not null && window.Sheet.ComboFor("background") is { } background &&
                    !ReferenceEquals(previousControl, background) &&
                    background.Items.OfType<ComboBoxItem>().Any(item => item.Tag is OptionDef { Id: "exp2-beach-cabana" }) == (to != "1"),
                    $"{destination}: rebuilt control and target options");
                Check(weightChip.IsEnabled == (to == "2.5") && wb.UseGraphWeights == (to == "2.5") &&
                    (to == "2.5" || Find<TextBlock>(window).Any(label => label.Text.Contains("Pesos v4 indisponíveis"))),
                    $"{destination}: compatible weights and visible warning");
                Check(wb.Sel.Values.Keys.Where(name => !name.StartsWith("outfit.")).All(wb.Catalog.Vars.ContainsKey) &&
                    wb.Sel.Lists.Keys.All(wb.Catalog.Vars.ContainsKey) && wb.Sel.Custom.Keys.All(wb.Catalog.Vars.ContainsKey),
                    $"{destination}: no fields from the previous catalog");
                if (to == "1")
                    Check(wb.Sel.Values["background"] == wb.Catalog.Vars["background"].Default &&
                        !wb.Locks.Overlaps(["background", "sceneLighting", "beachProps"]),
                        $"{destination}: removed expansion fields and reset incompatible background/lock");
                else if (previousCatalog.Vars.ContainsKey("sceneLighting"))
                    Check(wb.Sel.Values["background"] == "exp2-beach-cabana" && wb.Locks.Contains("background") &&
                        wb.Sel.Values["sceneLighting"] == "exp2-light-golden" && wb.Locks.Contains("sceneLighting") &&
                        wb.Sel.Lists["beachProps"].SequenceEqual(["exp2-prop-parasol"]) && wb.Locks.Contains("beachProps"),
                        $"{destination}: retained expansion values and locks");
                else
                    Check(wb.Sel.Values["sceneLighting"] == wb.Catalog.Vars["sceneLighting"].Default &&
                        wb.Sel.Lists["beachProps"].SequenceEqual(wb.Catalog.Vars["beachProps"].DefaultMany),
                        $"{destination}: applied new single and list defaults");
                Check(!wb.Sel.Values.ContainsKey("bustSize") && !wb.Locks.Contains("bustSize"),
                    $"{destination}: scoped morphology remains disabled in the workbench");
                Snapshot(to);
            }

            foreach (var version in new[] { "1", "2" })
            {
                var catalog = (await catalogs.LoadAsync(version)).Engine;
                var missing = catalog.Catalog.Prefabs.Where(pose =>
                {
                    var selection = catalog.SelectionRules.WithPose(catalog.DefaultSelection(), [], pose.Id);
                    return catalog.Build(selection).Text.Contains("{{");
                }).Select(pose => pose.Id).ToArray();
                Check(missing.Length == 0, $"legacy catalog {version}: all shared pose prompts resolve");
            }

            wb.UseGraphWeights = false;
            wb.Reset();
            wb.SetValue("background", "exp2-beach-cabana");
            wb.ToggleLock("background");
            wb.ToggleOption("hairAccessory", wb.Catalog.Vars["hairAccessory"].Find("ribbons")!);
            wb.ToggleOption("hairAccessory", wb.Catalog.Vars["hairAccessory"].Find("exp2-straw-hat")!);
            wb.ToggleLock("hairAccessory");
            wb.ToggleOption("accessory", wb.Catalog.Vars["accessory"].Find("glasses")!);
            wb.ToggleOption("accessory", wb.Catalog.Vars["accessory"].Find("exp2-gold-necklace")!);
            wb.ToggleLock("accessory");
            await Select(window, "1");
            Check(wb.Sel.Lists["hairAccessory"].SequenceEqual(["ribbons"]) && !wb.Locks.Contains("hairAccessory") &&
                wb.Sel.Lists["accessory"].SequenceEqual(["glasses"]) && !wb.Locks.Contains("accessory"),
                "all-incompatible lists get defaults and partially compatible lists retain their valid picks");
            await Select(window, "2.5");
            Check(wb.Sel.Values["background"] == "transparent" && !wb.Locks.Contains("background"),
                "round trip keeps the active migration without restoring removed values or locks");

            var exclusive = wb.Sel.Clone();
            exclusive.Lists["hairAccessory"] = ["ribbons", "bigbows"];
            wb.LoadSceneEditor(exclusive, ["hairAccessory"]);
            await Select(window, "2");
            Check(wb.Sel.Lists["hairAccessory"].SequenceEqual(["bigbows"]) && !wb.Locks.Contains("hairAccessory"),
                "destination rules resolve exclusive slots before keeping locks");

            wb.SetValue("background", "cafe");
            wb.ToggleLock("background");
            await wb.RollFromToolbar(pose: false);
            Check(wb.Sel.Values["background"] == "cafe", "retained lock controls the toolbar roll");
            await Select(window, "1");
            Check(Variants.Copies(wb, 1).Single().Catalog?.Version == "1" &&
                Variants.Options(wb, Variants.Expression).Count > 0, "legacy batch plan uses its own native rules");

            var provider = Find<ComboBox>(window.Studio).Single(combo => AutomationProperties.GetName(combo) == "Provedor de imagens");
            Ui.Select(provider, item => item is KeyValuePair<string, string> pair && pair.Key == "openai");
            var pending = window.Studio.Generate();
            await Select(window, "2");
            await pending;
            Check(wb.CatalogVersion == "2" && wb.Baseline is null && window.Studio.Current is null &&
                store.Recent(1).Single().Meta["catalogVersion"]!.GetValue<string>() == "1",
                "late simulated image preserves source metadata and does not set the destination baseline");

            wb.SetValue("background", "exp2-beach-cabana");
            wb.SaveFavorite("Catalog 2 fixture");
            var captured = Generation.New(wb.Sel.Clone(), wb.PromptText, "local:sdxl", "local") with { Catalog = wb.ActiveCatalog };
            await Select(window, "1");
            var favorite = wb.Favorites.Single();
            wb.LoadSelection(favorite.Selection);
            Check(wb.Sel.Values["background"] == "transparent" && !wb.Sel.Values.ContainsKey("sceneLighting") &&
                favorite.Selection.Values["background"] == "exp2-beach-cabana",
                "loading a favorite from another catalog keeps the active field domain and preserves the saved favorite");
            using (var profile = JsonDocument.Parse("""
                {"key":"sdxl","file":"fixture.safetensors","vae":null,"clip_skip":null,"sha256":"fixture",
                 "settings":{"width":1024,"height":1024,"steps":20,"cfg":7,"sampler":"euler","scheduler":"normal"}}
                """))
            {
                LocalWorkflow.Configure(wb.Engine);
                try
                {
                    LocalWorkflow.Build(profile.RootElement, captured, null, 1, out var sourceReceipt);
                    LocalWorkflow.Build(profile.RootElement, captured with { Catalog = null }, null, 1, out var fallbackReceipt);
                    Check(!System.Text.Json.Nodes.JsonNode.DeepEquals(sourceReceipt["prompt"], fallbackReceipt["prompt"]),
                        "local conditioning takes fields from the request's source catalog");
                }
                finally { LocalWorkflow.Configure((await catalogs.LoadAsync("2.5")).Engine); }
            }

            foreach (var kind in new[] { "missing", "corrupt" })
            {
                using var broken = withResource(_ => kind == "missing" ? throw new FileNotFoundException("Injected missing catalog.") : [0]);
                var failure = create(broken);
                var previous = failure.Bench;
                previous.UseGraphWeights = true;
                previous.SetValue("background", "cafe");
                previous.ToggleLock("background");
                previous.MarkSent();
                previous.EditPrompt("Preserved source prompt.");
                var state = previous.Sel.ToJson().ToJsonString();
                await Select(failure, "1");
                Check(ChosenVersion(failure) == "2.5" && previous.CatalogVersion == "2.5" && previous.CatalogRevision == 0 &&
                    previous.Sel.ToJson().ToJsonString() == state && previous.Baseline is not null &&
                    previous.PromptText == "Preserved source prompt." && previous.Locks.Contains("background") && previous.UseGraphWeights &&
                    Find<TextBlock>(failure).Any(label => label.Text.StartsWith("Falha ao carregar o catálogo v1")),
                    $"{kind} payload rolls back the selector and preserves the session");
                failure.Close();
            }

            var current = await catalogs.LoadAsync("2.5");
            var saved = new Workbench(current.Engine, dice: current.Dice);
            saved.SetValue("background", "cafe");
            await saved.SwitchCatalogAsync(await catalogs.LoadAsync("1"));
            saved.SetValue("background", "white");
            var reopened = new Workbench(current.Engine);
            Check(reopened.CatalogVersion == "2.5" && reopened.Sel.Values["background"] == "cafe",
                "restart restores the saved default workbench and leaves legacy edits in their session");
            await CheckAsyncSwitches(create, catalogs, resource, withResource, Check);
            window.Close();
        }
        catch (Exception failure) { error = failure.ToString(); }
        File.WriteAllText(report, JsonSerializer.Serialize(new { success = error is null, switches, checks, error },
            new JsonSerializerOptions { WriteIndented = true }));
        return error is null ? 0 : 1;
    }

    private static async Task CheckAsyncSwitches(Func<WorkbenchCatalogs, MainWindow> create, WorkbenchCatalogs catalogs,
        Func<string, byte[]> resource, Func<Func<string, byte[]>, WorkbenchCatalogs> withResource, Action<bool, string> check)
    {
        var uiThread = Environment.CurrentManagedThreadId;
        var firstLoad = new BackgroundGate();
        var attempts = 0;
        using var delayed = withResource(name =>
        {
            if (name == "catalogs.1.json" && Interlocked.Increment(ref attempts) == 1)
            {
                firstLoad.Block();
                throw new IOException("Late v1 load failure.");
            }
            return resource(name);
        });
        var window = create(delayed);
        var stale = Select(window, "1");
        try
        {
            check(await firstLoad.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)) != uiThread && !stale.IsCompleted &&
                window.CatalogPicker.IsEnabled && window.Bench.CatalogVersion == "2.5" &&
                Find<TextBlock>(window).Any(label => label.Text.StartsWith("Carregando catálogo v1")),
                "the native load runs off the dispatcher and the current workbench stays available");
            var lateFailure = delayed.LoadAsync("1");
            window.Bench.SetValue("background", "cafe");
            await Select(window, "2");
            check(window.Bench.CatalogVersion == "2" && window.Bench.Sel.Values["background"] == "cafe",
                "a newer request can finish first using edits made during the load");
            firstLoad.Release();
            try
            {
                await lateFailure;
                throw new InvalidOperationException("Expected the injected load failure.");
            }
            catch (IOException) { }
            await stale;
            check(window.Bench.CatalogVersion == "2" && ChosenVersion(window) == "2" &&
                !Find<TextBlock>(window).Any(text => text.Text.StartsWith("Falha ao carregar")),
                "completion of a superseded request cannot restore the picker or replace current feedback");
            await Select(window, "1");
            check(window.Bench.CatalogVersion == "1" && attempts == 2, "a failed background load can be retried");
        }
        finally
        {
            firstLoad.Release();
            window.Close();
        }

        var closingGate = new BackgroundGate();
        var closingLoads = 0;
        using var closingCatalogs = withResource(name =>
        {
            Interlocked.Increment(ref closingLoads);
            closingGate.Block();
            return resource(name);
        });
        var closing = create(closingCatalogs);
        var cancelled = Select(closing, "1");
        try
        {
            await closingGate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Select(closing, "2.5");
            await cancelled;
            check(!Find<TextBlock>(closing).Any(label => label.Text.StartsWith("Carregando catálogo")) &&
                closing.Bench.CatalogRevision == 0, "reselecting the active catalog cancels a pending switch");
            var closingSwitch = Select(closing, "1");
            var sharedLoad = closingCatalogs.LoadAsync("1");
            closing.Close();
            closingCatalogs.Dispose();
            await closingSwitch;
            check(!sharedLoad.IsCompleted && closing.Bench.CatalogRevision == 0 && closingLoads == 1,
                "closing cancels the switch promptly while a shared native load finishes in the background");
            closingGate.Release();
            await sharedLoad;
            check(closing.Bench.CatalogRevision == 0, "a late successful load cannot commit after the window closes");
        }
        finally { closingGate.Release(); }

        var current = await catalogs.LoadAsync("2.5");
        var legacy = await catalogs.LoadAsync("1");
        var migrationGate = new BackgroundGate();
        var oldWorkbench = new Workbench(current.Engine, transient: true);
        var migration = oldWorkbench.SwitchCatalogAsync(WithPausedOperation(legacy, "readLegacy", migrationGate));
        try
        {
            check(await migrationGate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)) != uiThread,
                "migration and prompt preparation run off the dispatcher");
            oldWorkbench.SetValue("background", "cafe");
            oldWorkbench.ToggleLock("background");
        }
        finally { migrationGate.Release(); }
        await migration;
        check(oldWorkbench.CatalogVersion == "1" && oldWorkbench.Sel.Values["background"] == "cafe" &&
            oldWorkbench.Locks.Contains("background"), "migration retries from the latest selection and locks");

        var cancelledMigrationGate = new BackgroundGate();
        using var cancellation = new CancellationTokenSource();
        var moving = new Workbench(current.Engine, transient: true);
        var cancelledMigration = moving.SwitchCatalogAsync(WithPausedOperation(legacy, "readLegacy", cancelledMigrationGate),
            cancellation.Token);
        try
        {
            await cancelledMigrationGate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            cancellation.Cancel();
            await moving.SwitchCatalogAsync(await catalogs.LoadAsync("2"));
        }
        finally { cancelledMigrationGate.Release(); }
        try
        {
            await cancelledMigration;
            throw new InvalidOperationException("Expected the superseded migration to be cancelled.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        check(moving.CatalogVersion == "2" && moving.CatalogRevision == 1,
            "cancelling an in-flight migration lets the newer catalog commit once");

        var rollGate = new BackgroundGate();
        var rollWorkbench = new Workbench(WithPausedOperation(current, "rollPosePlan", rollGate).Engine, transient: true);
        var oldRoll = rollWorkbench.RollFromToolbar(pose: true);
        try
        {
            await rollGate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await rollWorkbench.SwitchCatalogAsync(legacy);
        }
        finally { rollGate.Release(); }
        var switchedSelection = rollWorkbench.Sel;
        check(!await oldRoll && ReferenceEquals(rollWorkbench.Sel, switchedSelection),
            "a roll still running at commit cannot publish a previous-catalog selection");
    }

    private static Task Select(MainWindow window, string version)
    {
        Ui.Select(window.CatalogPicker, item => Equals(item, version));
        return window.CatalogSwitchCompletion;
    }

    private static WorkbenchCatalog WithPausedOperation(WorkbenchCatalog catalog, string operation, BackgroundGate gate) =>
        catalog with { Engine = new(catalog.Engine.Catalog, catalog.Engine.Provider,
            new PausingTransport(catalog.Engine.StudioGraph, operation, gate)) };

    private sealed class PausingTransport(IStudioGraphTransport inner, string operation, BackgroundGate gate) : IStudioGraphTransport
    {
        private int calls;

        public JsonElement Execute(string name, JsonElement input, JsonElement? request = null)
        {
            if (name == "studioSelection" && request is { } query && query.GetProperty("operation").GetString() == operation &&
                Interlocked.Increment(ref calls) == 1)
                gate.Block();
            return inner.Execute(name, input, request);
        }
    }

    private sealed class BackgroundGate
    {
        internal TaskCompletionSource<int> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Block()
        {
            Entered.TrySetResult(Environment.CurrentManagedThreadId);
            released.Task.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
        }

        internal void Release() => released.TrySetResult();
    }

    private static string? ChosenVersion(MainWindow window) => (window.CatalogPicker.SelectedItem as ComboBoxItem)?.Tag as string;

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(child =>
            child is T match ? new[] { match }.Concat(Find<T>(child)) : Find<T>(child));
}
