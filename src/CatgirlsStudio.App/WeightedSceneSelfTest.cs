using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using CatgirlsStudio.App.Studio;
using CatgirlsStudio.App.Views;
using CatgirlsStudio.Core;
using CatgirlsStudio.Engine;

namespace CatgirlsStudio.App;

internal static class WeightedSceneSelfTest
{
    public static void Run(string report, string pilot, SceneComposer composer, Generation generation, PackagedCatgirlEngine engine)
    {
        Check(generation.Api.Fake, "The desktop check requires fake image transport.");
        using var artifact = JsonDocument.Parse(File.ReadAllBytes(pilot));
        var source = artifact.RootElement;
        var fixture = source.GetProperty("fixture");
        var draft = SceneDraft.Parse(fixture.GetProperty("draft").GetRawText());
        var id = draft.ActiveCharacterIds.Single();
        var actor = draft.Characters[id];
        actor.Alias = "Weighted Studio fixture";
        actor.Attributes["hairColor"] = JsonSerializer.SerializeToElement("honey");
        actor.Locks.Add("attributes.hairColor");
        actor.Outfit.Mode = "ready";
        actor.Outfit.Slots["full"] = new() { PieceId = "exp2-bikini-classic" };
        var original = draft.Serialize();

        var pair = fixture.GetProperty("request");
        var request = JsonNode.Parse(pair.GetRawText())!.AsObject();
        const string selectedId = "landscape.read.full";
        var domain = source.GetProperty("exhaustiveOracle").GetProperty("candidates").EnumerateArray().ToArray();
        request["alternatives"] = JsonSerializer.SerializeToNode(domain.Select(row => new
        {
            id = row.GetProperty("id"), assignments = row.GetProperty("assignments")
        }));
        var options = JsonSerializer.SerializeToElement(request);
        var seeds = Enumerable.Range(0, 64).Select(seed => (ulong)seed).ToArray();
        var sampled = engine.Weighted.Sample(JsonSerializer.SerializeToElement(draft, SceneDraft.Json),
            StudioWeightedSelection.SamplingRequest(options, "chaos", seeds));
        var seed = sampled.GetProperty("sampling").GetProperty("draws").EnumerateArray()
            .First(draw => draw.GetProperty("id").GetString() == selectedId).GetProperty("seed").GetUInt64();

        using (var process = Process.GetCurrentProcess())
        {
            var window = new SceneWindow(null, composer, generation, engine.Weighted);
            window.Open(draft);
            Check(!window.IsVisible && !window.Composition.Text.Contains("1536x1024", StringComparison.Ordinal) &&
                window.Composition.EffectiveActions?.Count == 0, "Opening a scene performed an unrequested roll.");
            var rolled = window.RollWeighted(options, "chaos", seed);
            Check(rolled.SelectedId == selectedId && draft.Serialize() == original, "The weighted roll changed its input or selected the wrong ID.");
            var current = window.Draft.Characters[id];
            Check(window.Draft.Scene.Attributes["format"].GetString() == "landscape" &&
                window.Composition.EffectiveActions?[id] == "read" &&
                window.Composition.Text.Contains("1536x1024", StringComparison.Ordinal) &&
                window.Composition.Text.Contains("open book", StringComparison.OrdinalIgnoreCase),
                "Studio did not compose the drawn format and reading action.");
            Check(current.Alias == actor.Alias && current.Locks.SetEquals(actor.Locks) &&
                current.Attributes["hairColor"].GetString() == "honey" &&
                JsonSerializer.Serialize(current.Outfit, SceneDraft.Json) == JsonSerializer.Serialize(actor.Outfit, SceneDraft.Json),
                "The weighted roll changed identity, locks or wardrobe.");

            var receipt = window.Draft.Extensions![StudioWeightedSelection.ReceiptKey];
            var replay = engine.Weighted.Sample(receipt.GetProperty("draft"), receipt.GetProperty("request"));
            Check(JsonElement.DeepEquals(replay, rolled.Result) && receipt.GetProperty("sdkId").GetString() == engine.Identity.SdkId,
                "The persisted weighted receipt did not replay.");
            var saved = new SceneStore().Load();
            Check(saved?.Serialize() == window.Draft.Serialize(), "The weighted result was not saved by the scene window.");

            window.Enqueue();
            var job = window.Queue.Jobs.Single();
            job.Model = Pricing.Models.Keys.First();
            job.Quality = "medium";
            var prepared = generation.ForScene(job, new("weighted-test", 1, "weighted scene")).GetAwaiter().GetResult();
            Check(job.Selection.Values["format"] == "landscape" && job.Prompt == window.Composition.Text &&
                prepared.Body["size"]?.GetValue<string>() == "1536x1024" &&
                prepared.Body["prompt"]?.GetValue<string>() == job.Prompt &&
                SceneDraft.Parse(prepared.Scene!.Document).Extensions!.ContainsKey(StudioWeightedSelection.ReceiptKey),
                "The normal queue did not carry the selected scene, prompt and receipt to request construction.");

            var referenced = saved!.Clone();
            referenced.Characters[id].References = JsonSerializer.SerializeToElement(new[] { "fixture-reference" });
            referenced.Characters[id].Locks.Clear();
            window.Open(referenced);
            var locked = window.RollWeighted(JsonSerializer.SerializeToElement(new
            {
                alternatives = new[] { new { id = "different-hair", assignments = new[] { new
                {
                    owner = id, axis = "catalog#/k:vars/k:hairColor", value = "catalog#/k:vars/k:hairColor/k:options/id:platinum"
                } } } }
            }), "chaos", 0);
            Check(locked.Draft is null && locked.Result.GetProperty("status").GetString() == "UNSAT" &&
                locked.Result.GetProperty("candidates")[0].GetProperty("reasons")[0].GetProperty("code").GetString() == "locked-choice" &&
                window.Draft.Serialize() == referenced.Serialize() && new SceneStore().Load()?.Serialize() == referenced.Serialize(),
                "The weighted flow modified a referenced NPC or persisted an unsuccessful roll.");

            var fake = new FakeDraw(pair.GetProperty("alternatives").EnumerateArray().Single(row => row.GetProperty("id").GetString() == "landscape"));
            var fakeWeighted = new StudioWeightedSelection(fake, () => JsonSerializer.SerializeToElement(new[] { new
            {
                vertex = "catalog#/k:vars/k:format", name = "catalog.format", multiple = false,
                choices = new[] { new { vertex = "catalog#/k:vars/k:format/k:options/id:landscape", sourceId = "landscape" } }
            } }), engine.Identity.CatalogRef, engine.Identity.SdkId);
            var fakeWindow = new SceneWindow(null, composer, generation, fakeWeighted);
            fakeWindow.Open(SceneDraft.Parse(original));
            Check(fake.Calls == 0, "The normal editor called weighted operations before opt-in.");
            var fakeRoll = fakeWindow.RollWeighted(pair, "chaos", ulong.MaxValue);
            Check(fake.Calls == 1 && fakeRoll.SelectedId == "landscape" &&
                fakeWindow.Composition.Text.Contains("1536x1024", StringComparison.Ordinal),
                "The hidden scene editor did not apply a draw from the fake transport.");
            Check(!window.IsVisible && !fakeWindow.IsVisible, "The check started a visible Studio window.");

            var runtimeModules = process.Modules.Cast<ProcessModule>()
                .Where(row => row.ModuleName.Equals("coreclr.dll", StringComparison.OrdinalIgnoreCase) ||
                    row.ModuleName.Equals("wpfgfx_cor3.dll", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(row => row.ModuleName, row => row.FileName, StringComparer.OrdinalIgnoreCase);
            Write(report, new { status = "passed", transport = "simulated", engine.Identity, runtimeModules,
                desktopAssembly = typeof(System.Windows.Window).Assembly.Location, selectedId,
                receipt, prompt = job.Prompt, effectiveActions = prepared.Scene!.EffectiveActions,
                size = prepared.Body["size"]!.GetValue<string>(), npcIdentityLock = locked.Result,
                fakeWeightedCalls = fake.Calls, providerRequests = 0, generatedImages = 0 });
        }
    }

    private sealed class FakeDraw(JsonElement alternative) : IStudioGraphTransport
    {
        public int Calls { get; private set; }

        public JsonElement Execute(string operation, JsonElement input, JsonElement? request = null)
        {
            Calls++;
            Check(operation == "weightedSample" && request is not null, "The fake received an unexpected operation.");
            var options = request!.Value;
            Check(options.GetProperty("temperature").GetString() == "chaos" &&
                options.GetProperty("seeds")[0].GetUInt64() == ulong.MaxValue, "The fake received an unexpected sample request.");
            return JsonSerializer.SerializeToElement(new
            {
                schemaVersion = "catgirl.scene-weighted-selection/1", catalogRef = input.GetProperty("catalogRef"),
                preferenceRevision = options.GetProperty("preferenceRevision"), status = "SAT", complete = true,
                candidates = new[] { new { id = "landscape", status = "eligible", assignments = alternative.GetProperty("assignments") } },
                sampling = new { mode = "chaos", draws = new[] { new { id = "landscape", seed = ulong.MaxValue } } }
            });
        }
    }

    public static void Failure(string output, Exception error) => Write(output, new { status = "failed", error = error.ToString() });
    private static void Write(string output, object result) => SceneStore.Write(output, JsonSerializer.Serialize(result, SceneDraft.Json));
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
