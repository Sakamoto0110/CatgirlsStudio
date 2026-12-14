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
using CatgirlsStudio.App.Studio;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.App;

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
        SceneComposer composer, StudioWeightedSelection weighted)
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
            await CheckProviders(wb, store, composer, weighted, Check);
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
            {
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
        var real = App.ImageTransport([]);
        check(real is OpenAiImages, "normal startup chooses OpenAI");
        foreach (var flag in new[] { "--simulate", "--fake", "--selftest", "--checkpoint-report", "--layout-report" })
        {
            var mode = App.ImageTransport([flag]);
            check(mode is FakeImages, flag + " isolates OpenAI");
        }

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

        {
            var unknown = Generation.New(wb.Sel.Clone(), "Local isolation probe", "local:unavailable-test-model", "local");
            try
            {
                await window.Studio.Gen.Run(unknown);
                throw new InvalidOperationException("An unavailable local model was accepted.");
            }
            catch (StudioException)
            {
                check(transport.Calls == 1, "unsupported models never reach OpenAI");
            }
        }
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
