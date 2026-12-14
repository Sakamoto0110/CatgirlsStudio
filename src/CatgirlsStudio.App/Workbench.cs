using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.App;

/// <summary>A saved favorite: a name, a selection and, when it was typed by hand, the prompt.</summary>
internal sealed record Favorite(string Name, Selection Selection, DateTimeOffset At, string? ManualPrompt = null);

/// <summary>
/// Everything the page keeps in app.js, without UI: the selection, locked fields, the base
/// for quick edits, favorites and the dice. Saved in %AppData%\CatgirlStudio.
/// </summary>
internal sealed class Workbench
{
    static string Folder => AppPaths.Data;
    static string StateFile => Path.Combine(Folder, "state.json");
    static string FavoritesFile => Path.Combine(Folder, "favorites.json");
    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };
    const int MaxFavorites = 60;

    readonly Random random = new();
    readonly bool transient;
    WorkbenchCatalog activeCatalog;
    internal WorkbenchCatalog ActiveCatalog => activeCatalog;
    GraphDice? dice => activeCatalog.Dice;
    internal bool HasGraphWeights => dice is not null;
    internal string CatalogVersion => activeCatalog.Version;
    internal long CatalogRevision { get; private set; }
    long rollRevision;
    bool useWeights;
    string temperature = "normal";
    public bool UseGraphWeights
    {
        get => useWeights && dice is not null;
        set
        {
            if (dice is null || useWeights == value) return;
            useWeights = value;
            WeightStatus = value ? "Pesos v4 ativos nos próximos sorteios" : "";
            Save();
            NotifyRollInputChanged();
        }
    }
    public string WeightTemperature
    {
        get => temperature;
        set
        {
            if (value == temperature || value is not ("low" or "normal" or "high" or "chaos")) return;
            temperature = value;
            WeightStatus = "";
            Save();
            NotifyRollInputChanged();
        }
    }
    public string WeightStatus { get; private set; } = "";

    public PromptEngine Engine => activeCatalog.Engine;
    internal StudioSelectionBridge SelectionRules => Engine.SelectionRules;
    public Catalog Catalog => Engine.Catalog;
    /// <summary>The outfit rules (data/outfits.json); {{outfit}} comes from here.</summary>
    public OutfitEngine Outfit => (OutfitEngine)Engine.Provider!;
    public Selection Sel { get; private set; }
    public HashSet<string> Locks { get; } = [];
    /// <summary>What was last sent (copied, opened or generated): the quick edit compares against it.</summary>
    public Selection? Baseline { get; private set; }
    public BuildResult Result { get; private set; }
    public List<Favorite> Favorites { get; } = [];

    /// <summary>The prompt as edited by hand, or null while the built one is used.</summary>
    public string? ManualPrompt { get; private set; }
    // the built prompt when the hand edit started: if it differs now, fields changed after the edit
    string? manualBase;

    /// <summary>The prompt that copy, open and generate use: the hand-edited one, or the built one.</summary>
    public string PromptText => ManualPrompt ?? Result.Text;

    /// <summary>Fields changed after the prompt was edited by hand (the edited text does not follow them).</summary>
    public bool ManualOutdated => ManualPrompt is not null && manualBase != Result.Text;

    /// <summary>Raised after any change to the selection, locks or baseline.</summary>
    public event Action? Changed;

    public Workbench(PromptEngine engine, bool transient = false, GraphDice? dice = null)
    {
        activeCatalog = new(WorkbenchCatalogs.DefaultVersion, engine, dice);
        this.transient = transient;
        Sel = SelectionRules.Defaults();
        if (!transient) Restore();
        Result = engine.Build(Sel);
    }

    /// <returns>Whether the committed switch replaced a hand-edited prompt.</returns>
    internal async Task<bool> SwitchCatalogAsync(WorkbenchCatalog target, CancellationToken cancellationToken = default)
    {
        while (target.Version != CatalogVersion)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourceCatalog = activeCatalog;
            var revision = rollRevision;
            var source = Sel.Clone();
            var sourceLocks = Locks.ToArray();
            var (selection, locks, result) = await Task.Run(
                () => PrepareCatalogSwitch(target.Engine, source, sourceLocks, cancellationToken), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(sourceCatalog, activeCatalog)) return false;
            if (revision != rollRevision || !Locks.SetEquals(sourceLocks)) continue;

            var hadManualPrompt = ManualPrompt is not null;
            ApplyCatalogSwitch(target, selection, locks, result);
            return hadManualPrompt;
        }
        return false;
    }

    private static (Selection Selection, string[] Locks, BuildResult Result) PrepareCatalogSwitch(
        PromptEngine engine, Selection source, string[] sourceLocks, CancellationToken cancellationToken)
    {
        var rules = engine.SelectionRules;
        var stored = rules.ReadLegacy(JsonSerializer.SerializeToElement(source.ToJson()));
        foreach (var (field, options) in stored.Lists.ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (options.Count == 0 && source.Lists.TryGetValue(field, out var previous) && previous.Count > 0)
            {
                stored.Lists.Remove(field);
                continue;
            }
            stored.Lists[field] = [];
            foreach (var option in options) stored = rules.ToggleOption(stored, field, option);
        }
        foreach (var field in stored.Custom.Keys.ToArray())
            if (engine.Catalog.Vars[field] is { Multi: true } or { SceneOnly: true }) stored.Custom.Remove(field);
        var selection = rules.Restore(stored);
        var outfitFields = source.Values.Keys.Where(field => field.StartsWith("outfit.", StringComparison.Ordinal)).ToArray();
        var locks = sourceLocks.Where(key =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var field = key.StartsWith("attributes.", StringComparison.Ordinal) ? key[11..] : key;
            if (engine.Catalog.Vars.TryGetValue(field, out var definition))
                return definition.Multi
                    ? stored.Lists.TryGetValue(field, out var kept) && kept.SequenceEqual(source.Lists.GetValueOrDefault(field) ?? [])
                    : stored.Values.ContainsKey(field);
            if (field is "pose" or "prefabId" or "pose.prefabId") return selection.PrefabId == source.PrefabId;
            var matching = outfitFields.Where(name => rules.IsLocked([key], name)).ToArray();
            return matching.Length > 0 && matching.All(stored.Values.ContainsKey);
        }).ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        return (selection, locks, engine.Build(selection));
    }

    private void ApplyCatalogSwitch(WorkbenchCatalog target, Selection selection, string[] locks, BuildResult result)
    {
        var previousState = (activeCatalog, Sel, Result, Baseline, ManualPrompt, manualBase, WeightStatus, CatalogRevision);
        var previousLocks = Locks.ToArray();
        activeCatalog = target;
        Sel = selection;
        Result = result;
        Locks.Clear();
        Locks.UnionWith(locks);
        Baseline = null;
        DropManual();
        WeightStatus = "";
        CatalogRevision++;
        try
        {
            NotifyRollInputChanged();
        }
        catch
        {
            (activeCatalog, Sel, Result, Baseline, ManualPrompt, manualBase, WeightStatus, CatalogRevision) = previousState;
            Locks.Clear();
            Locks.UnionWith(previousLocks);
            Changed?.Invoke();
            throw;
        }
        Save();
    }

    internal void LoadSceneEditor(Selection selection, IEnumerable<string> locks)
    {
        Sel = selection.Clone();
        Locks.Clear();
        Locks.UnionWith(SelectionRules.EditorLocks(locks));
        Update(save: false);
    }

    public Prefab Prefab => Engine.FindPrefab(Sel.PrefabId);

    void Update(bool save = true)
    {
        Result = Engine.Build(Sel);
        if (save) Save();
        NotifyRollInputChanged();
    }

    void NotifyRollInputChanged()
    {
        rollRevision++;
        Changed?.Invoke();
    }

    /* ------------------------------------------------------------ changes */

    public void SelectPrefab(string id)
    {
        Sel = WithPose(id);
        Update();
    }

    /// <summary>The current fields with another pose, as picking that pose would leave them:
    /// the pose's defaults apply, locked fields stay. Nothing on screen changes.</summary>
    public Selection WithPose(string prefabId) => SelectionRules.WithPose(Sel, Locks, prefabId);

    public Selection ApplyVariant(string field, string id) => SelectionRules.ApplyVariant(Sel, Locks, field, id);

    public void SetValue(string name, string id)
    {
        Sel = SelectionRules.SetValue(Sel, name, id);
        Update();
    }

    /// <summary>An outfit value ("outfit.mode", "outfit.top", "outfit.top.color"...): the outfit
    /// editor only offers what the piece allows, and the engine re-checks it when reading.</summary>
    public void SetOutfit(string key, string value) => SetValue(key, value);

    /// <summary>The prompt typed by hand. Typing it back to the built text drops the edit.</summary>
    public void EditPrompt(string text)
    {
        if (text == Result.Text) DropManual();
        else
        {
            if (ManualPrompt is null) manualBase = Result.Text;
            ManualPrompt = text;
        }
        Save();
        NotifyRollInputChanged();
    }

    /// <summary>Back to the prompt built from the fields.</summary>
    public void UseBuiltPrompt()
    {
        DropManual();
        Save();
        NotifyRollInputChanged();
    }

    void DropManual() => (ManualPrompt, manualBase) = (null, null);

    public void SetCustom(string name, string text)
    {
        Sel = SelectionRules.SetCustom(Sel, name, text);
        Update();
    }

    /// <summary>Multi-choice: turns an option on or off; options sharing a slot exclude each other.</summary>
    public void ToggleOption(string name, OptionDef opt)
    {
        Sel = SelectionRules.ToggleOption(Sel, name, opt.Id);
        Update();
    }

    public void ToggleLock(string name)
    {
        SelectionRules.ToggleLock(Locks, name);
        Update();
    }

    /// <summary>Locks these fields (an NPC's identity), so poses and the dice leave them alone.</summary>
    public void Lock(IEnumerable<string> names)
    {
        SelectionRules.AddLocks(Locks, names);
        Update();
    }

    public void Randomize(string name)
    {
        if (UseGraphWeights && SelectionRules.IsLocked(Locks, name)) return;
        WeightStatus = "";
        var next = UseGraphWeights && dice!.Supports(name)
            ? Pick(Choices(name))
            : SelectionRules.Roll(Sel, name, Locks, random, transient, Outfit.Randomize);
        if (next is null) return;
        if (UseGraphWeights && !dice!.Supports(name)) WeightStatus = "Campo sem pesos v4 · sorteio padrão";
        Sel = next;
        Update();
    }

    IEnumerable<Selection> Choices(string name)
    {
        var variable = Catalog.Vars[name];
        if (!variable.Multi)
        {
            foreach (var option in variable.Options)
                yield return SelectionRules.SetValue(Sel, name, option.Id);
            yield break;
        }
        // Use native slot-aware proposals, retaining multiplicity as the prior.
        for (var i = 0; i < 16; i++)
            yield return SelectionRules.Roll(Sel, name, Locks, random)!;
    }

    Selection Pick(IEnumerable<Selection> choices)
    {
        try
        {
            var outcome = dice!.Draw(choices, temperature, random);
            if (outcome.Spread > 0 && temperature != "chaos") influenced++;
            WeightStatus = temperature == "chaos" ? "Caos · chances uniformes" :
                outcome.Spread == 0 ? "Mesmo peso nas opções elegíveis" :
                $"v4 · {outcome.Eligible} opções · {outcome.Evidence} conexões na escolha";
            return outcome.Selection;
        }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or ArgumentException or JsonException)
        {
            skipped++;
            WeightStatus = "Sem avaliação válida · escolha mantida";
            return Sel;
        }
    }

    int influenced, skipped;

    /// <summary>Run large domains on a private selection, then publish once on the dispatcher.</summary>
    internal async Task<bool> RollFromToolbar(bool pose)
    {
        var revision = rollRevision;
        var selection = Sel.Clone();
        var locks = Locks.ToArray();
        var useGraphWeights = UseGraphWeights;
        var mode = temperature;
        var startedCatalog = activeCatalog;
        var scratch = await Task.Run(() =>
        {
            var work = new Workbench(startedCatalog.Engine, transient: true, dice: startedCatalog.Dice)
            {
                Sel = selection, useWeights = useGraphWeights, temperature = mode
            };
            work.Locks.UnionWith(locks);
            if (pose) work.RandomPose(); else work.RandomizeAll();
            return work;
        });
        if (rollRevision != revision || !Locks.SetEquals(locks)) return false;
        Sel = scratch.Sel;
        WeightStatus = scratch.WeightStatus;
        Update();
        return true;
    }

    /// <summary>Re-rolls every reached, unlocked field (three passes, so fields a new choice opens get
    /// rolled too). The species stays: a cat-girl does not turn human by chance (its own dice still rolls it).</summary>
    public void RandomizeAll()
    {
        influenced = skipped = 0;
        WeightStatus = "";
        var touched = new List<string>();
        for (var pass = 0; ; pass++)
        {
            var (fields, morePasses) = SelectionRules.RollFields(Engine.Build(Sel).Used, Locks, touched, pass);
            foreach (var name in fields)
                Sel = UseGraphWeights && dice!.Supports(name)
                    ? Pick(Choices(name))
                    : SelectionRules.Roll(Sel, name, Locks, random, rollOutfit: Outfit.Randomize)!;
            touched.AddRange(fields);
            if (!morePasses) break;
        }
        if (UseGraphWeights)
            WeightStatus = $"v4 · {influenced} campos com chances ajustadas" +
                (skipped == 0 ? "" : $" · {skipped} mantidos sem avaliação");
        Update();
    }

    public void RandomPose()
    {
        if (UseGraphWeights && (Locks.Contains("pose") || Locks.Contains("pose.prefabId"))) return;
        Sel = UseGraphWeights ? Pick(Catalog.Prefabs.Where(p => p.Id != Sel.PrefabId).Select(p => WithPose(p.Id)))
            : SelectionRules.RollPose(Sel, Locks, random);
        Update();
    }

    public void Reset()
    {
        Locks.Clear();
        DropManual();
        Sel = SelectionRules.Defaults();
        Sel = WithPose(Sel.PrefabId);
        Update();
    }

    /// <summary>Loads a saved selection (favorite, image). A hand-edited prompt saved with it comes
    /// back too; otherwise the prompt goes back to the built one.</summary>
    public void LoadSelection(Selection s, string? manualPrompt = null)
    {
        DropManual();
        Sel = Resolve(s);
        Result = Engine.Build(Sel);
        if (manualPrompt is not null && manualPrompt != Result.Text) (ManualPrompt, manualBase) = (manualPrompt, Result.Text);
        Update();
    }

    /// <summary>A saved selection (favorite, image) filled in the way loading it fills the fields.
    /// Nothing on screen changes.</summary>
    public Selection Resolve(Selection s) =>
        SelectionRules.Resolve(Sel, SelectionRules.ReadLegacy(JsonSerializer.SerializeToElement(s.ToJson())));

    /// <summary>The current selection becomes the base the quick edit compares against.</summary>
    public void MarkSent() => SetBaseline(Sel);

    public void SetBaseline(Selection s)
    {
        Baseline = s.Clone();
        Update();
    }

    public EditRequestResult EditRequest() => Baseline is null ? new EditRequestResult([], "") : Engine.EditRequest(Baseline, Sel);

    /* ---------------------------------------------------------- favorites */

    public void SaveFavorite(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) name = Prefab.Name + " " + DateTime.Now.ToString("dd/MM/yyyy");
        Favorites.Insert(0, new Favorite(name.Trim(), Sel.Clone(), DateTimeOffset.Now, ManualPrompt));
        if (Favorites.Count > MaxFavorites) Favorites.RemoveRange(MaxFavorites, Favorites.Count - MaxFavorites);
        SaveFavorites();
        Changed?.Invoke();
    }

    public void DeleteFavorite(Favorite f)
    {
        Favorites.Remove(f);
        SaveFavorites();
        Changed?.Invoke();
    }

    /* -------------------------------------------------------------- disk */

    void Restore()
    {
        try
        {
            if (File.Exists(StateFile))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(StateFile));
                var root = doc.RootElement;
                useWeights = root.TryGetProperty("useGraphWeights", out var enabled) && enabled.ValueKind == JsonValueKind.True;
                if (root.TryGetProperty("weightTemperature", out var mode) && mode.ValueKind == JsonValueKind.String &&
                    mode.GetString() is "low" or "normal" or "high" or "chaos") temperature = mode.GetString()!;
                if (root.TryGetProperty("selection", out var sel)) Sel = SelectionRules.Restore(SelectionRules.ReadLegacy(sel));
                if (root.TryGetProperty("locks", out var locks))
                    Locks.UnionWith(SelectionRules.RestoreLocks(locks));
                if (root.TryGetProperty("baseline", out var b) && b.ValueKind == JsonValueKind.Object) Baseline = SelectionRules.ReadLegacy(b);
                if (root.TryGetProperty("manualPrompt", out var mp) && mp.ValueKind == JsonValueKind.String)
                {
                    ManualPrompt = mp.GetString();
                    manualBase = root.TryGetProperty("manualBase", out var mb) && mb.ValueKind == JsonValueKind.String ? mb.GetString() : null;
                }
            }
            else Sel = WithPose(Sel.PrefabId);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Sel = WithPose(Sel.PrefabId); // a broken state file just means starting fresh
        }
        try
        {
            if (File.Exists(FavoritesFile))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(FavoritesFile));
                foreach (var f in doc.RootElement.EnumerateArray())
                    Favorites.Add(new Favorite(
                        f.GetProperty("name").GetString() ?? "",
                        SelectionRules.ReadLegacy(f.GetProperty("selection")),
                        f.TryGetProperty("at", out var at) && at.TryGetDateTimeOffset(out var when) ? when : DateTimeOffset.Now,
                        f.TryGetProperty("prompt", out var fp) && fp.ValueKind == JsonValueKind.String ? fp.GetString() : null));
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or KeyNotFoundException)
        {
            // unreadable favorites: start with none rather than fail to open
        }
    }

    void Save()
    {
        if (transient || CatalogVersion != WorkbenchCatalogs.DefaultVersion) return;
        var state = new JsonObject
        {
            ["useGraphWeights"] = UseGraphWeights,
            ["weightTemperature"] = temperature,
            ["selection"] = Sel.ToJson(),
            ["locks"] = new JsonArray(Locks.Select(l => (JsonNode)JsonValue.Create(l)).ToArray()),
            ["baseline"] = Baseline?.ToJson(),
            ["manualPrompt"] = ManualPrompt,
            ["manualBase"] = manualBase
        };
        Write(StateFile, state.ToJsonString(Pretty));
    }

    void SaveFavorites()
    {
        if (transient) return;
        var list = new JsonArray(Favorites.Select(f => (JsonNode)new JsonObject
        {
            ["name"] = f.Name,
            ["selection"] = f.Selection.ToJson(),
            ["at"] = f.At.ToString("o"),
            ["prompt"] = f.ManualPrompt
        }).ToArray());
        Write(FavoritesFile, list.ToJsonString(Pretty));
    }

    static void Write(string path, string text)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, text);
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // saving is a convenience; the app keeps working without it
        }
    }
}
