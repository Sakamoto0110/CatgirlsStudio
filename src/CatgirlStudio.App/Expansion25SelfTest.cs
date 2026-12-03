using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CatgirlStudio.App.Studio;
using CatgirlStudio.Core;

namespace CatgirlStudio.App;

internal static class Expansion25SelfTest
{
    static IEnumerable<T> Walk<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        foreach (var item in Walk<T>(child)) yield return item;
    }

    public static async Task Run(MainWindow main, List<string> log)
    {
        void Check(string id, bool passed)
        {
            if (!passed) throw new InvalidOperationException("2.5 scene check failed: " + id);
            log.Add("2.5 WPF " + id + " passed");
        }
        foreach (var filename in new[] { "catalog.json", "outfits.json", "prefabs.json", "scene25.json" })
        {
            using var resource = typeof(App).Assembly.GetManifestResourceStream("CatgirlStudio." + filename)!;
            log.Add($"2.5 embedded SHA-256 {filename} {Convert.ToHexStringLower(SHA256.HashData(resource))}");
        }
        var scene = main.ShowScenes();
        void Count(int value)
        {
            var picker = Walk<ComboBox>(scene).Single(x => x.Name == "ActiveCharacterCount");
            picker.SelectedIndex = value;
        }
        Count(2);
        var ids = scene.Draft.ActiveCharacterIds.ToArray();
        scene.Draft.Characters[ids[0]].Alias = "Ayla";
        scene.Draft.Characters[ids[1]].Alias = "Mira";
        scene.Draft.Characters[ids[1]].Locks.Add("attributes.hairColor");
        scene.Open(scene.Draft);
        Check("ui-03 actual count control", ids.Length == 2 && scene.Draft.Characters.Count == 2);
        Count(0);
        Check("ui-00 strict preview after selecting zero", !scene.Composition.Text.Contains("Participant") &&
            scene.Draft.Characters[ids[1]].Locks.Contains("attributes.hairColor"));
        var stored = new SceneStore().Load()!;
        scene.Open(stored);
        Count(1);
        Count(2);
        Check("ui-02 stored activation order and attributes", scene.Draft.ActiveCharacterIds.SequenceEqual(ids) &&
            scene.Draft.Characters[ids[1]].Alias == "Mira");

        void Choose(string name, string value)
        {
            var picker = Walk<ComboBox>(scene).Single(control => control.Name == name);
            picker.SelectedItem = picker.Items.OfType<ComboBoxItem>().Single(item => item.Content as string == value);
        }
        scene.Draft.Characters[ids[0]].Attributes["idlePose"] = JsonSerializer.SerializeToElement("neutral");
        scene.Open(scene.Draft);
        Choose("SceneAction", "Read");
        Choose("SceneAction2", "Turn a page");
        Choose("SceneAction", "Photograph");
        Check("ui-07 complement picker follows its main action", !scene.Composition.Text.Contains("Turns a page") &&
            scene.Draft.Characters[ids[0]].Action?.RetainedAction2?["read"] == "turn-page");
        Choose("SceneAction", "Read");
        Check("ui-08 action control restores retained complement", scene.Composition.Text.Contains("Turns a page"));
        scene.Draft.Characters[ids[0]].Action = null;
        scene.Draft.Interactions.Add(new() { Id = "wpf-wave", SourceId = ids[0], TargetId = ids[1], TypeId = "wave-to" });
        scene.Open(scene.Draft);
        Choose("InteractionResponse", "Wave back");
        Choose("InteractionType", "Point out");
        Check("ui-09 response picker retains the old response in its interaction", !scene.Composition.Text.Contains("waves back") &&
            scene.Draft.Interactions.Single().RetainedResponses?["wave-to"].TypeId == "wave-back");
        scene.Draft.Interactions.Clear();

        scene.Open(scene.Draft);
        void ChooseCatalog(string id)
        {
            var picker = Walk<ComboBox>(scene).Single(control => control.Items.OfType<ComboBoxItem>()
                .Any(item => item.Tag is OptionDef option && option.Id == id));
            picker.SelectedItem = picker.Items.OfType<ComboBoxItem>().Single(item => item.Tag is OptionDef option && option.Id == id);
        }
        ChooseCatalog("exp2-beach-black");
        ChooseCatalog("exp2-light-golden");
        ChooseCatalog("exp2-rose-noir");
        const string landscape = "black volcanic sand beach with contrasting pale surf and distant cliffs";
        const string lighting = "low warm golden sunlight";
        const string palette = "dusty rose, charcoal and restrained warm accents";
        Check("context pickers feed the two-participant preview", scene.Composition.Text.Contains(landscape, StringComparison.Ordinal) &&
            scene.Composition.Text.Contains(lighting, StringComparison.Ordinal) &&
            scene.Composition.Text.Contains(palette, StringComparison.Ordinal));
        scene.Enqueue();
        var waiting = scene.Queue.Jobs.Single();
        var serialized = waiting.Scene!.Document;
        Count(0);
        Check("ui-19 queued snapshot is immutable", SceneDraft.Parse(serialized).ActiveCharacterIds.SequenceEqual(ids) &&
            !scene.Composition.Text.Contains("Participant") && waiting.Scene.Document == serialized);
        scene.Enqueue();
        scene.Enqueue();
        scene.Queue.Start(Pricing.Models.Keys.First(), "medium");
        scene.Queue.Stop();
        Check("ui-19 queued cancellation is reused", scene.Queue.Count(JobState.Waiting) >= 1);
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35)))
            while (scene.Queue.Busy) await Task.Delay(100, timeout.Token);
        var saved = waiting.Image;
        Check("ui-19 fake generation saved original scene", saved is not null &&
            saved.Meta["sceneDraft"]?["activeCharacterIds"]?.AsArray().Count == 2 &&
            saved.Prompt.Contains(landscape, StringComparison.Ordinal) && saved.Prompt.Contains(lighting, StringComparison.Ordinal) &&
            saved.Prompt.Contains(palette, StringComparison.Ordinal));

        Count(2);
        var reference = main.Studio.Gen.Store.Recent(10).First();
        scene.Draft.Characters[ids[0]].References = JsonSerializer.SerializeToElement(new[] { reference.Id });
        scene.Draft.Characters[ids[1]].References = JsonSerializer.SerializeToElement(new[] { reference.Id });
        scene.Open(scene.Draft);
        Check("ui-18 provider rejects ambiguous identity mapping", Generation.SceneLimit(scene.Composition) is not null &&
            scene.Composition.References.Select(r => r.CharacterId).SequenceEqual(ids));
        scene.Draft.Characters[ids[1]].References = null;
        var single = scene.Draft.Clone();
        single.SetActive([ids[0]]);
        scene.Open(single);
        scene.Enqueue();
        var refJob = scene.Queue.Jobs.Last();
        refJob.Model = Pricing.Models.Keys.First();
        refJob.Quality = "medium";
        var request = await main.Studio.Gen.ForScene(refJob, new("test-fixture", 1, "reference"));
        Check("ui-18 single reference is explicitly mapped", request.Endpoint == "edits" &&
            request.Scene?.References.Single().CharacterId == ids[0] &&
            request.Body["prompt"]!.GetValue<string>().Contains("identity reference for Participant 1"));

        var imported = scene.Draft.Clone();
        var thirdId = "third-fixture";
        imported.Characters.Add(thirdId, new CharacterDraft { Alias = "Kira" });
        imported.SetActive([.. ids, thirdId]);
        var original = imported.Serialize();
        scene.Open(imported);
        var count = scene.Queue.Jobs.Count;
        scene.Enqueue();
        Check("ui-13 N>2 original remains read-only and cannot enqueue", scene.OverCapacity &&
            scene.Queue.Jobs.Count == count && scene.Draft.Serialize() == original);
        scene.CreateVariant(ids);
        Check("ui-13 editable variant preserves suspended records", !scene.OverCapacity &&
            scene.Draft.Characters.ContainsKey(thirdId) && imported.ActiveCharacterIds.Count == 3);

        var store = new SceneStore();
        store.SaveFavorite("WPF fixture", scene.Draft);
        var favorite = store.SavedFavorites().Single(path => Path.GetFileName(path).StartsWith("WPF fixture", StringComparison.Ordinal));
        var loaded = SceneDraft.Parse(File.ReadAllText(favorite));
        Check("ui-22 favorite includes suspended actors, locks and references", loaded.Characters.Count == 3 &&
            loaded.Characters[ids[1]].Locks.Contains("attributes.hairColor") &&
            loaded.Characters[ids[0]].References?.GetArrayLength() == 1);
        scene.Close();
    }
}
