using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CatgirlStudio.App.Studio;
using CatgirlStudio.Core;

namespace CatgirlStudio.App;

/// <summary>Isolated desktop smoke. The cloud path always fails the test if called.</summary>
internal static class CheckpointTest
{
    internal static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    internal static async Task<int> Run(string path, PromptEngine engine, GraphDice dice, ImageStore store,
        SceneComposer composer, StudioWeightedSelection weighted, bool local)
    {
        var checks = new List<string>();
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            checks.Add(label);
        }
        var output = new Dictionary<string, object> { ["checks"] = checks, ["revision"] = dice.Revision };
        void Save() => File.WriteAllText(path, JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
        try
        {
            var wb = new Workbench(engine, dice: dice);
            if (!local) await CheckProviders(wb, store, composer, weighted, Check);
            var fake = new FakeImages { FailNext = 1 };
            var main = new MainWindow(wb, fake, store, composer, weighted);
            Check(!wb.UseGraphWeights, "disabled by default");
            wb.SelectPrefab("mirror-selfie-full");
            var controls = Descendants(main).ToList();
            void Select(string name, string id)
            {
                var box = controls.OfType<ComboBox>().Single(c => AutomationProperties.GetName(c) == name);
                box.SelectedItem = box.Items.OfType<ComboBoxItem>().Single(
                    item => item.Tag is KeyValuePair<string, string> kv && kv.Key == id);
            }
            var chip = controls.OfType<ToggleButton>().Single(b => b.Content as string == "Usar pesos v4");
            chip.IsChecked = true;
            chip.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Select("Temperatura do sorteio com pesos", "low");
            Check(wb.UseGraphWeights && wb.WeightTemperature == "low", "WPF weight controls");
            Select("Provedor de imagens", "local");
            if (LocalGeneration.SelectableModels.Count > 0)
            {
                foreach (var id in LocalGeneration.SelectableModels.Keys)
                {
                    Select("Modelo da GPU local", id);
                    Check(main.Studio.Model == id && main.Studio.Quality == "local", id);
                }
                Select("Modelo da GPU local", "local:noobai");
                var visual = (FrameworkElement)main.Content;
                visual.Measure(new Size(1760, 1000));
                visual.Arrange(new Rect(0, 0, 1760, 1000));
                visual.UpdateLayout();
                var bitmap = new RenderTargetBitmap(1760, 1000, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                File.WriteAllBytes(Path.ChangeExtension(path, "png"), Png.Encode(bitmap));
            }
            var restored = new Workbench(engine, dice: dice);
            Check(restored.UseGraphWeights && restored.WeightTemperature == "low", "toggle and temperature persisted");
            var formats = wb.Catalog.Vars["format"].Options.Select(o => wb.SelectionRules.SetValue(wb.Sel, "format", o.Id));
            var test = dice.Draw(formats, "low", new Random(1));
            output["formatProbe"] = new { test.Spread, test.Eligible, test.Evidence };
            Check(test.Spread > 0 && test.Eligible > 1, "unequal native scores in mirror format domain");
            wb.ToggleLock("format");
            var locked = wb.Sel.Values["format"];
            wb.Randomize("format");
            Check(wb.Sel.Values["format"] == locked, "locked field unchanged");
            var clock = Stopwatch.StartNew();
            await wb.RollFromToolbar(true);
            output["poseMs"] = clock.ElapsedMilliseconds;
            output["pose"] = wb.WeightStatus;
            Check(wb.Sel.PrefabId != "mirror-selfie-full" && wb.Sel.Values["format"] == locked, "weighted pose with locked format");
            wb.SelectPrefab("idle");
            clock.Restart();
            await wb.RollFromToolbar(false);
            output["allMs"] = clock.ElapsedMilliseconds;
            output["all"] = wb.WeightStatus;
            Check(wb.Sel.Values["format"] == locked && !wb.WeightStatus.Contains("mantidos"), "weighted roll all");
            wb.UseGraphWeights = false;
            wb.RandomPose();
            Check(wb.Sel.Values["format"] == locked, "original pose roll");
            wb.Reset();
            wb.SelectPrefab("idle");
            wb.SetValue("background", "white");
            wb.SetValue("format", "portrait");
            var generation = new Generation(fake, store);
            output["models"] = LocalGeneration.Models.Keys;
            var image = Generation.New(wb.Sel.Clone(), wb.PromptText,
                main.Studio.Model, main.Studio.Quality);
            Check(main.Studio.IsLocal && main.Studio.Simulated == !local, "selected transport matches mode");
            Save();
            if (local)
            {
                Check(LocalGeneration.Enabled && LocalGeneration.Available, "GPU enabled");
                var blocked = image.Body.DeepClone().AsObject();
                blocked["background"] = "transparent";
                try { await generation.Run(image with { Body = blocked }); throw new InvalidOperationException("Unexpected transparency"); }
                catch (StudioException e) { Check(e.Message.Contains("opaco"), "transparency refused locally"); }
                var first = (await generation.Run(image)).Images.Single();
                Check(!first.Meta["localGeneration"]!["positive"]!.ToString().Contains("camera at eye level",
                    StringComparison.OrdinalIgnoreCase), "eye-level framing converted to a viewpoint");
                Check(first.Meta["transport"]!.ToString() == "comfyui" && first.CostUsd == 0 &&
                    Png.SizeOf(File.ReadAllBytes(first.Path)) == (1024, 1536), "local txt2img and final size");
                output["first"] = first.Path;
                Save();
                var edit = await Generation.EditOf(first, "An adult cat woman wearing a blue jacket in a bright meadow, anime art.",
                    wb.Sel.Clone(), "local:noobai", "local");
                var second = (await generation.Run(edit)).Images.Single();
                Check(second.Parent == first.Id && second.CostUsd == 0 && second.Meta["transport"]!.ToString() == "comfyui", "local img2img");
                output["second"] = second.Path;
            }
            else
            {
                Check(!LocalGeneration.Enabled, "fake mode disables local startup");
                var simulated = (await generation.Run(image)).Images.Single();
                Check(simulated.Meta["transport"]!.ToString() == "simulated" && simulated.CostUsd == 0, "local simulation");
            }
            Check(fake.FailNext == 1 && generation.Spent == 0, "no cloud request");
            GC.KeepAlive(main);
            output["success"] = true;
            Save();
            return 0;
        }
        catch (Exception e)
        {
            output["error"] = e.ToString();
            Save();
            return 1;
        }
    }

    static async Task CheckProviders(Workbench wb, ImageStore store, SceneComposer composer,
        StudioWeightedSelection weighted, Action<bool, string> check)
    {
        var real = App.ImageTransports([]);
        check(real.Cloud is OpenAiImages && real.LocalEnabled, "normal startup chooses real transports");
        foreach (var flag in new[] { "--simulate", "--fake", "--selftest", "--checkpoint-report", "--layout-report" })
        {
            var mode = App.ImageTransports([flag]);
            check(mode.Cloud is FakeImages && !mode.LocalEnabled, flag + " isolates both transports");
        }
        check(App.ImageTransports(["--checkpoint-report", "--local-smoke"]) is { Cloud: FakeImages, LocalEnabled: true },
            "legacy explicit local smoke keeps cloud isolated");

        string? key = null;
        var transport = new RecordingTransport();
        using var http = new HttpClient(transport);
        var api = new OpenAiImages(http, () => key);
        var window = new MainWindow(wb, api, store, composer, weighted);
        check(transport.Calls == 0, "opening the workbench submits no generation request");
        check(window.Studio.ProviderIssue?.Contains(OpenAiImages.KeyVariable) == true,
            "OpenAI without a key shows configuration");
        var generate = Descendants(window).OfType<Button>().Single(button =>
            button.Content is Panel { Children: [_, TextBlock label] } && label.Text.StartsWith("Gerar imagem"));
        check(!generate.IsEnabled, "OpenAI generation is disabled without a key");
        const string prompt = "  Preserve this manual prompt.\nSecond line.  ";
        var cloud = Generation.New(wb.Sel.Clone(), prompt, window.Studio.Model,
            window.Studio.Quality, handEdited: true);
        try
        {
            await api.PostAsync(cloud.Endpoint, cloud.Body, default);
            throw new InvalidOperationException("An unconfigured request was accepted.");
        }
        catch (StudioException)
        {
            check(transport.Calls == 0, "missing key fails before making an HTTP request");
        }
        key = "test-credential";
        wb.SetValue("background", "white");
        check(generate.IsEnabled && ((TextBlock)((Panel)generate.Content).Children[1]).Text.Contains("US$"),
            "configured OpenAI shows its estimate before sending");
        try { await window.Studio.Gen.Run(cloud); }
        catch (StudioException) when (transport.Calls == 1) { }
        check(transport.Calls == 1 && transport.Prompt == prompt,
            "OpenAI uses the injected HTTP transport and preserves the exact prompt");

        var provider = Descendants(window).OfType<ComboBox>().Single(box => AutomationProperties.GetName(box) == "Provedor de imagens");
        provider.SelectedIndex = 1;
        check(window.Studio.IsLocal && !((TextBlock)((Panel)generate.Content).Children[1]).Text.Contains("US$") &&
            window.Studio.EstimateSuffix(1) == "", "local generation and queue labels omit cost");

        LocalGeneration.Enabled = true;
        try
        {
            var unknown = Generation.New(wb.Sel.Clone(), "Local isolation probe", "local:unavailable-test-model", "local");
            try
            {
                await window.Studio.Gen.Run(unknown);
                throw new InvalidOperationException("An unavailable local model was accepted.");
            }
            catch (StudioException e)
            {
                check(e.Message.Contains("local") && transport.Calls == 1, "local failure never reaches OpenAI");
            }
        }
        finally { LocalGeneration.Enabled = false; }
    }

    sealed class RecordingTransport : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public string? Prompt { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Prompt = body.RootElement.GetProperty("prompt").GetString();
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
    }
}
