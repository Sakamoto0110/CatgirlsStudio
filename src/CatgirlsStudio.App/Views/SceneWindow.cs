using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CatgirlsStudio.App.Studio;
using CatgirlsStudio.Core;
using Microsoft.Win32;

namespace CatgirlsStudio.App.Views;

internal sealed class SceneWindow : Window
{
    private sealed record Choice(string? Id, string Label);
    readonly SceneComposer composer;
    readonly StudioWeightedSelection weighted;
    readonly SceneStore store = new();
    readonly Generation generation;
    readonly StudioPanel? studio;
    readonly Workbench sceneEditor;
    readonly Workbench characterEditor;
    readonly StackPanel activation = new(), sceneExtra = new(), characterExtra = new(), interactions = new();
    readonly TextBox preview = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 180 };
    readonly TextBox diagnostics = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 115 };
    readonly TextBlock status = Ui.Text("", "Small");
    readonly TextBlock queueSettings = Ui.Text("", "Small", new Thickness(0, 0, 0, 6));
    readonly StackPanel controls = new() { Orientation = Orientation.Horizontal };
    readonly ListBox jobs = new() { Height = 125 };
    readonly Tabs tabs;
    readonly Button enqueue, submit, retry, variant, weightedButton;
    SceneDraft draft;
    SceneComposition composition;
    JsonElement domains;
    string? selected;
    bool syncing;
    bool canSave = true;

    internal BatchQueue Queue { get; }
    internal SceneDraft Draft => draft;
    internal SceneComposition Composition => composition;
    internal bool OverCapacity => draft.ActiveCharacterIds.Count > Generation.SceneCapacity;

    internal SceneWindow(Window? owner, SceneComposer composer, Generation generation, StudioWeightedSelection weighted, StudioPanel? studio = null)
    {
        if (owner is not null) Owner = owner;
        this.composer = composer;
        this.generation = generation;
        this.weighted = weighted;
        this.studio = studio;
        Queue = new(generation);
        Title = "Catgirls Studio · Cenas 2.5";
        Width = 1220;
        Height = 860;
        MinWidth = 840;
        MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Ui.Res<Brush>("Bg");
        Foreground = Ui.Res<Brush>("Ink");
        try { draft = composer.UpgradeDraft(store.Load() ?? composer.New()); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            draft = composer.New();
            canSave = false;
            status.Text = "A cena anterior foi preservada. Importe uma cena ou use Exportar. " + e.Message;
        }
        selected = Ids(composer.Edit(draft, new { operation = "editorDomains" }).GetProperty("report"),
            "preferredCharacterIds").FirstOrDefault();
        composition = composer.Build(draft);
        var engine = composer.Selections.Engine;
        sceneEditor = new(engine, transient: true);
        characterEditor = new(engine, transient: true);
        sceneEditor.Changed += () => EditorChanged(scene: true);
        characterEditor.Changed += () => EditorChanged(scene: false);
        var sceneSheet = new CharacterSheet(sceneEditor, "Campos da cena", composer.Selections.IsGlobalField, () => composition.SceneFields,
            sceneFields: true);
        var characterSheet = new CharacterSheet(characterEditor, "Personagem selecionada", key => !composer.Selections.IsGlobalField(key),
            sceneCharacter: true);
        tabs = new(new TabControl(),
            Tab("Cena", WithHeader(sceneExtra, sceneSheet)),
            Tab("Personagem", WithHeader(characterExtra, characterSheet)),
            Tab("Interações", Scroll(interactions)));

        controls.Children.Add(Ui.Button("Importar", click: (_, _) => Import()));
        controls.Children.Add(Ui.Button("Exportar", click: (_, _) => Export()));
        controls.Children.Add(Ui.Button("Favoritar", click: (_, _) => Favorite()));
        controls.Children.Add(Ui.Button("Favoritos", click: (_, _) => OpenFavorite()));
        variant = Ui.Button("Criar variante", click: (_, _) => Variant());
        controls.Children.Add(variant);
        weightedButton = Ui.Button("Weighted selection…", click: (_, _) => ChooseWeightedSelection());
        controls.Children.Add(weightedButton);
        enqueue = Ui.Button("Enfileirar cena", click: (_, _) => Enqueue());
        submit = Ui.Button("Gerar lote", click: (_, _) => Queue.Start(QueueModel, QueueQuality));
        retry = Ui.Button("Tentar falhas", click: (_, _) => Queue.RetryFailed(QueueModel, QueueQuality,
            job => studio?.JobIssue(job, retry: true) is null));
        var actions = new WrapPanel();
        actions.Children.Add(enqueue);
        actions.Children.Add(submit);
        actions.Children.Add(Ui.Button("Pausar fila", click: (_, _) => Queue.Stop()));
        actions.Children.Add(retry);
        actions.Children.Add(Ui.Button("Copiar prompt", click: (_, _) => Clipboard.SetText(composition.Text)));

        var right = new DockPanel { Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        DockPanel.SetDock(queueSettings, Dock.Bottom);
        DockPanel.SetDock(jobs, Dock.Bottom);
        DockPanel.SetDock(diagnostics, Dock.Bottom);
        right.Children.Add(actions);
        right.Children.Add(queueSettings);
        right.Children.Add(jobs);
        right.Children.Add(diagnostics);
        right.Children.Add(preview);
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(tabs.Control);
        Grid.SetColumn(right, 1);
        body.Children.Add(right);
        var header = new StackPanel { Children = { controls, activation, status }, Margin = new Thickness(0, 0, 0, 12) };
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(body);
        Content = root;
        Queue.Changed += RefreshQueue;
        if (studio is not null)
        {
            studio.SettingsChanged += RefreshQueue;
            Closed += (_, _) => studio.SettingsChanged -= RefreshQueue;
        }
        ToolTipService.SetShowOnDisabled(submit, true);
        ToolTipService.SetShowOnDisabled(retry, true);
        Closing += (_, e) =>
        {
            if (Queue.Busy && owner?.IsVisible == true)
            {
                Queue.Stop();
                e.Cancel = Queue.Busy;
                if (e.Cancel) status.Text = "Aguarde a conclusão das imagens em processamento.";
            }
        };
        Refresh();
        RefreshQueue();
    }

    private sealed class Tabs
    {
        public TabControl Control { get; }
        public TabItem Character { get; }
        public TabItem Interactions { get; }
        public Tabs(TabControl control, TabItem scene, TabItem character, TabItem interactions)
        {
            Control = control;
            Character = character;
            Interactions = interactions;
            Control.Items.Add(scene);
            Control.Items.Add(character);
            Control.Items.Add(interactions);
        }
    }

    static TabItem Tab(string title, UIElement content) => new() { Header = title, Content = content };
    static ScrollViewer Scroll(UIElement content) => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    static DockPanel WithHeader(UIElement head, UIElement body)
    {
        var panel = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        panel.Children.Add(head);
        panel.Children.Add(body);
        return panel;
    }

    string DisplayName(string id) => draft.Characters.TryGetValue(id, out var actor)
        ? $"{(string.IsNullOrWhiteSpace(actor.Alias) ? "Personagem" : actor.Alias)} · {id[..Math.Min(id.Length, 8)]}" : id;
    IEnumerable<Choice> Participants(IEnumerable<string> ids) => ids.Select(id => new Choice(id, DisplayName(id)));
    static IEnumerable<Choice> Choices(IEnumerable<string> ids, IEnumerable<SceneDefinition> definitions, bool allowNone = false)
    {
        if (allowNone) yield return new(null, "Nenhuma");
        foreach (var id in ids) yield return new(id, definitions.First(definition => definition.Id == id).Label);
    }

    static string[] Ids(JsonElement owner, string name) =>
        owner.GetProperty(name).EnumerateArray().Select(row => row.GetString()!).ToArray();

    static SceneDraft EditedDraft(JsonElement result) => SceneDraft.Parse(result.GetProperty("draft").GetRawText());

    void Edit(object request)
    {
        draft = EditedDraft(composer.Edit(draft, request));
        Changed();
    }

    static string? TargetId(SceneTarget? target) => target?.Kind switch
    {
        "scene" => "scene",
        "character" when target.Id is not null => "c:" + target.Id,
        "interaction" when target.Id is not null => "i:" + target.Id,
        _ => null
    };

    ComboBox Pick(IEnumerable<Choice> opts, string? current, Action<string?> change)
    {
        var combo = Ui.Combo(opts, item => ((Choice)item).Label);
        Ui.Select(combo, item => item is Choice option && option.Id == current);
        combo.SelectionChanged += (_, _) =>
        {
            if (!syncing && combo.SelectedItem is ComboBoxItem { Tag: Choice item }) Run(() => change(item.Id));
        };
        return combo;
    }

    static FrameworkElement Row(string label, UIElement control) => Ui.Row(label, control);

    void Refresh()
    {
        composition = composer.Build(draft);
        syncing = true;
        try
        {
            if (selected is null || !draft.ActiveCharacterIds.Contains(selected))
                selected = draft.ActiveCharacterIds.FirstOrDefault();
            domains = composer.Edit(draft, new { operation = "editorDomains", characterId = selected }).GetProperty("report");
            RebuildActivation();
            RebuildScene();
            RebuildCharacter();
            RebuildInteractions();
            sceneEditor.LoadSceneEditor(composer.Selections.ForScene(draft), draft.Scene.Locks);
            if (selected is not null && draft.Characters.TryGetValue(selected, out var character))
                characterEditor.LoadSceneEditor(composer.Selections.ForCharacter(draft, selected), character.Locks);
            tabs.Control.IsEnabled = !OverCapacity;
            tabs.Character.IsEnabled = selected is not null;
            tabs.Interactions.IsEnabled = draft.ActiveCharacterIds.Count > 0 && !OverCapacity;
            if (tabs.Control.SelectedItem is TabItem { IsEnabled: false }) tabs.Control.SelectedIndex = 0;
            variant.IsEnabled = OverCapacity;
            weightedButton.IsEnabled = !OverCapacity && draft.Legacy?.Compatibility != true;
            UpdatePreview();
        }
        finally { syncing = false; }
    }

    void UpdatePreview()
    {
        preview.Text = composition.Text;
        var failure = Generation.SceneLimit(composition);
        diagnostics.Text = string.Join("\n", composition.Issues.Select(i => $"{i.Kind} · {i.Scope}: {i.Detail}"));
        if (failure is not null) diagnostics.Text = failure + "\n" + diagnostics.Text;
        enqueue.IsEnabled = failure is null;
    }

    void EditorChanged(bool scene)
    {
        if (syncing || OverCapacity) return;
        if (scene)
        {
            composer.Selections.CaptureScene(draft, sceneEditor.Sel, composer.Selections.ForScene(draft));
            sceneEditor.SelectionRules.MergeEditorLocks(draft.Scene.Locks, sceneEditor.Locks);
        }
        else if (selected is not null)
        {
            var actor = draft.Characters[selected];
            composer.Selections.CaptureCharacter(actor, characterEditor.Sel, composer.Selections.ForCharacter(draft, selected));
            characterEditor.SelectionRules.MergeEditorLocks(actor.Locks, characterEditor.Locks);
        }
        composition = composer.Build(draft);
        if (scene)
        {
            syncing = true;
            try { RebuildScene(); }
            finally { syncing = false; }
        }
        UpdatePreview();
        Save();
    }

    void RebuildActivation()
    {
        activation.Children.Clear();
        var count = draft.ActiveCharacterIds.Count;
        if (OverCapacity)
        {
            activation.Children.Add(Ui.Text($"{count} personagens ativas · somente leitura", "H2"));
            return;
        }
        var countPicker = Pick(
            Enumerable.Range(0, Generation.SceneCapacity + 1).Select(n => new Choice(n.ToString(), n.ToString())), count.ToString(),
            value => { if (int.TryParse(value, out var n)) SetCount(n); });
        countPicker.Name = "ActiveCharacterCount";
        activation.Children.Add(Row("Ativas", countPicker));
        if (count == 0) activation.Children.Add(Ui.Text("Sem personagem ativa", "Small"));
        else
        {
            var pick = Pick(Participants(draft.ActiveCharacterIds), selected, id => { selected = id; Refresh(); });
            pick.Name = "EditingParticipant";
            activation.Children.Add(Ui.Row("Em edição", pick,
                Ui.Button("Inverter ordem", click: (_, _) =>
                    Run(() => ApplyActivation(new { operation = "reverseActiveOrder" })))));
            if (count == 2) activation.Children.Add(Ui.Text("Ao reduzir para uma, a personagem em edição permanece ativa.", "Small"));
            var query = Ui.Input("Alias ou ID completo");
            activation.Children.Add(Ui.Row("Localizar", query, Ui.Button("Selecionar", click: (_, _) => Run(() =>
            {
                var report = composer.Edit(draft, new { operation = "resolveAlias", input = query.Text }).GetProperty("report");
                var matches = Ids(report, "matches");
                if (matches.Length != 1 || !draft.ActiveCharacterIds.Contains(matches[0]))
                {
                    status.Text = matches.Length > 1 ? "Alias ambíguo. Use o ID: " + string.Join(", ", matches) : "Sem personagem ativa correspondente.";
                    return;
                }
                selected = matches[0];
                Refresh();
            }))));
        }
        var inactive = Ids(domains, "inactiveCharacterIds");
        if (inactive.Length > 0)
        {
            activation.Children.Add(Row("Reativar ou trocar", Pick(Participants(inactive), null, id =>
                {
                    if (id is not null)
                        ApplyActivation(new { operation = "replaceActiveCharacter", characterId = id, selectedCharacterId = selected }, id);
                })));
        }
    }

    internal void SetCount(int count)
    {
        var newCharacterIds = Enumerable.Range(0, Generation.SceneCapacity).Select(_ => Guid.NewGuid().ToString("N")).ToArray();
        ApplyActivation(new { operation = "setActiveCount", count, selectedCharacterId = selected, newCharacterIds });
    }

    void ApplyActivation(object request, string? editingId = null)
    {
        var result = composer.Edit(draft, request);
        draft = EditedDraft(result);
        if (result.GetProperty("report").TryGetProperty("preferredCharacterIds", out var order))
            (draft.Scene.Extensions ??= new(StringComparer.Ordinal))["studioActiveOrder"] = order.Clone();
        if (editingId is not null) selected = editingId;
        Changed();
    }

    void RebuildScene()
    {
        sceneExtra.Children.Clear();
        var colors = composer.Selections.Engine.Catalog.Lists.GetValueOrDefault("colors") ?? [];
        if (composition.SceneFields.Contains("sceneAccentColor"))
        {
            var value = draft.Scene.Attributes.TryGetValue("sceneAccentColor", out var color) && color.ValueKind == JsonValueKind.String
                ? color.GetString() : null;
            sceneExtra.Children.Add(Row("Cor do cenário", Pick(colors.Select(c => new Choice(c.Id, c.Pt)), value, id =>
            {
                draft.Scene.Attributes["sceneAccentColor"] = JsonSerializer.SerializeToElement(id);
                Changed();
            })));
        }
        sceneExtra.Children.Add(Row("Preset de cena", Pick(Ids(domains, "scenePresetIds").Select(id => new Choice(id, id)), null, id =>
        {
            if (id is not null) Edit(new { operation = "applyScenePreset", presetId = id });
        })));
        var fields = Ids(domains, "sceneTargetFields");
        if (fields.Length == 0) return;
        var targets = domains.GetProperty("sceneTargets").EnumerateArray()
            .Select(row => row.Deserialize<SceneTarget>(SceneDraft.Json)!).ToArray();
        var options = new List<Choice> { new(null, "Automático") };
        foreach (var target in targets)
        {
            var relation = target.Kind == "interaction" ? draft.Interactions.First(row => row.Id == target.Id) : null;
            var label = target.Kind switch
            {
                "scene" => "Somente o ambiente",
                "character" => DisplayName(target.Id!),
                _ => $"{DisplayName(relation!.SourceId)} → {DisplayName(relation.TargetId)}"
            };
            options.Add(new(TargetId(target), label));
        }
        foreach (var field in fields)
            sceneExtra.Children.Add(Row("Alvo · " + composer.Selections.Engine.Catalog.Vars[field].Label,
                Pick(options, TargetId(draft.Scene.Targets.GetValueOrDefault(field)), id =>
                    Edit(new { operation = "sceneTarget", field, target = targets.FirstOrDefault(target => TargetId(target) == id) }))));
    }

    void RebuildCharacter()
    {
        characterExtra.Children.Clear();
        if (selected is null || !draft.Characters.TryGetValue(selected, out var actor)) return;
        var characterId = selected;
        var actorDomain = domains.GetProperty("actor");
        var alias = Ui.Input("Alias opcional");
        alias.Text = actor.Alias ?? "";
        alias.LostKeyboardFocus += (_, _) =>
        {
            if (!syncing && (actor.Alias ?? "") != alias.Text) Run(() =>
            {
                actor.Alias = string.IsNullOrWhiteSpace(alias.Text) ? null : alias.Text;
                Changed();
            });
        };
        characterExtra.Children.Add(Row("Alias", alias));
        characterExtra.Children.Add(Row("Preset do personagem", Pick(
            Ids(actorDomain, "prefabIds").Select(id => new Choice(id,
                composer.Selections.Engine.Catalog.Prefabs.First(prefab => prefab.Id == id).Name)), actor.Pose?.PrefabId, id =>
            {
                if (id is not null) Edit(new { operation = "applyPrefab", characterId, prefabId = id });
            })));
        var action = Pick(Choices(Ids(actorDomain, "actionIds"), composer.Catalog.Actions, allowNone: true),
            actor.Action?.ActionId, id => Edit(new { operation = "action", characterId, actionId = id }));
        action.Name = "SceneAction";
        action.IsEnabled = actorDomain.GetProperty("actionEnabled").GetBoolean();
        characterExtra.Children.Add(Ui.Row("Ação", action, LockAction(actor, "action.actionId")));
        var allowed = Ids(actorDomain, "action2Ids");
        if (allowed.Length > 0)
        {
            var complement = Pick(Choices(allowed, composer.Catalog.Action2, allowNone: true), actor.Action?.Action2Id,
                id => Edit(new { operation = "action2", characterId, action2Id = id }));
            complement.Name = "SceneAction2";
            complement.IsEnabled = actorDomain.GetProperty("action2Enabled").GetBoolean();
            characterExtra.Children.Add(Ui.Row("Complemento", complement, LockAction(actor, "action.action2Id")));
        }
        var currentRef = actor.References is { ValueKind: JsonValueKind.Array } r
            ? r.EnumerateArray().FirstOrDefault().ToString() : null;
        var images = new[] { new Choice(null, "Nenhuma") }.Concat(
            generation.Store.Recent(80).Select(img => new Choice(img.Id, img.FileName)));
        characterExtra.Children.Add(Row("Referência", Pick(images, currentRef, id =>
        {
            actor.References = id is null ? null : JsonSerializer.SerializeToElement(new[] { id });
            Changed();
        })));
        var copySources = Ids(actorDomain, "copySourceIds");
        if (copySources.Length > 0)
            characterExtra.Children.Add(Ui.Button("Copiar traços de…", click: (_, _) => Run(() => CopyTraits(characterId, copySources))));
    }

    CheckBox LockAction(CharacterDraft actor, string path)
    {
        var button = new CheckBox { Content = "Travar", IsChecked = actor.Locks.Contains(path), VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => Run(() =>
        {
            if (button.IsChecked == true) actor.Locks.Add(path);
            else actor.Locks.Remove(path);
            Changed();
        });
        return button;
    }

    void RebuildInteractions()
    {
        interactions.Children.Clear();
        var ids = draft.ActiveCharacterIds;
        var types = Ids(domains, "interactionTypeIds");
        if (domains.GetProperty("canCreateInteraction").GetBoolean())
        {
            string source = ids[0], target = ids[1], type = types[0];
            interactions.Children.Add(Row("Origem", Pick(Participants(ids), source, id => source = id!)));
            interactions.Children.Add(Row("Alvo", Pick(Participants(ids), target, id => target = id!)));
            interactions.Children.Add(Row("Interação", Pick(Choices(types, composer.Catalog.InteractionTypes), type, id => type = id!)));
            interactions.Children.Add(Ui.Button("Criar interação", click: (_, _) => Run(() => Edit(new
            {
                operation = "createInteraction", interactionId = Guid.NewGuid().ToString("N"),
                sourceId = source, targetId = target, typeId = type
            }))));
        }
        foreach (var (relation, domain) in draft.Interactions.Zip(domains.GetProperty("interactions").EnumerateArray()))
        {
            var interactionId = relation.Id;
            var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            panel.Children.Add(Ui.Text($"{DisplayName(relation.SourceId)} → {DisplayName(relation.TargetId)} · {relation.Id}", "Small"));
            panel.Children.Add(Row("Origem", Pick(Participants(Ids(domain, "sourceIds")), relation.SourceId, id =>
                Edit(new { operation = "retargetInteraction", interactionId, sourceId = id }))));
            panel.Children.Add(Row("Alvo", Pick(Participants(Ids(domain, "targetIds")), relation.TargetId, id =>
                Edit(new { operation = "retargetInteraction", interactionId, targetId = id }))));
            var typeChoice = Pick(Choices(types, composer.Catalog.InteractionTypes), relation.TypeId,
                id => Edit(new { operation = "interactionType", interactionId, typeId = id }));
            typeChoice.Name = "InteractionType";
            panel.Children.Add(Row("Tipo", typeChoice));
            var options = Choices(Ids(domain, "responseIds"), composer.Catalog.ResponseTypes, allowNone: true);
            var response = Pick(options, relation.Response?.TypeId,
                id => Edit(new { operation = "response", interactionId, typeId = id }));
            response.Name = "InteractionResponse";
            response.IsEnabled = domain.GetProperty("responseEnabled").GetBoolean();
            panel.Children.Add(Row($"Resposta de {DisplayName(relation.TargetId)}", response));
            panel.Children.Add(Ui.Button("Remover interação", click: (_, _) =>
                Run(() => Edit(new { operation = "removeInteraction", interactionId }))));
            interactions.Children.Add(Ui.Card(panel));
        }
    }

    void CopyTraits(string target, IReadOnlyList<string> sources)
    {
        var source = sources[0];
        var content = new StackPanel { Margin = new Thickness(16) };
        var popup = Dialog("Copiar traços", content);
        content.Children.Add(Row("Origem", Pick(Participants(sources), source, id => source = id!)));
        content.Children.Add(Ui.Text("Destino · " + DisplayName(target), "Small"));
        var checks = Ids(domains, "identityFields").Select(key => composer.Selections.Engine.Catalog.Vars[key]).Select(field =>
            new CheckBox { Content = field.Label, Tag = field.Key, Margin = new Thickness(4) }).ToArray();
        foreach (var check in checks) content.Children.Add(check);
        content.Children.Add(Ui.Button("Copiar selecionados", click: (_, _) => popup.DialogResult = true));
        if (popup.ShowDialog() != true) return;
        var fields = checks.Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToArray();
        var result = composer.Edit(draft, new { operation = "copyAppearance", sourceId = source, targetId = target, fields });
        draft = EditedDraft(result);
        status.Text = $"{Ids(result.GetProperty("report"), "copied").Length} campos copiados. Os campos travados foram mantidos.";
        Changed();
    }

    Window Dialog(string title, UIElement content) => new()
    {
        Owner = this, Title = title, Width = 440, MaxHeight = 650, SizeToContent = SizeToContent.Height,
        WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = Scroll(content),
        Background = Background, Foreground = Foreground
    };

    void Import() => Run(() =>
    {
        var dialog = new OpenFileDialog { Filter = "Cena ou configuração JSON|*.json" };
        if (dialog.ShowDialog(this) == true) Open(store.Import(dialog.FileName, composer));
    });

    internal void Open(SceneDraft next)
    {
        draft = composer.UpgradeDraft(next);
        canSave = true;
        selected = draft.ActiveCharacterIds.FirstOrDefault();
        Changed();
    }

    void ChooseWeightedSelection() => Run(() =>
    {
        var file = new OpenFileDialog { Title = "Open a weighted selection request", Filter = "JSON request|*.json" };
        if (file.ShowDialog(this) != true) return;
        using var request = JsonDocument.Parse(File.ReadAllBytes(file.FileName));
        var content = new StackPanel { Margin = new Thickness(16) };
        var popup = Dialog("Weighted scene selection", content);
        var feedback = Ui.Text("", "Small");
        feedback.TextWrapping = TextWrapping.Wrap;
        var temperature = "normal";
        var seed = Ui.Input("Seed");
        seed.Text = BinaryPrimitives.ReadUInt64LittleEndian(RandomNumberGenerator.GetBytes(sizeof(ulong)))
            .ToString(CultureInfo.InvariantCulture);
        content.Children.Add(Ui.Text(Path.GetFileName(file.FileName), "Small"));
        content.Children.Add(Row("Temperature", Pick(
            new[] { "low", "normal", "high", "chaos" }.Select(mode => new Choice(mode, mode)), temperature,
            mode => temperature = mode!)));
        content.Children.Add(Row("Seed", seed));
        content.Children.Add(Ui.Button("Rank alternatives", click: (_, _) => Run(() =>
            feedback.Text = DescribeWeighted(weighted.Rank(composer, draft, request.RootElement)), feedback)));
        content.Children.Add(Ui.Button("Roll scene", click: (_, _) => Run(() =>
        {
            if (!ulong.TryParse(seed.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
                throw new ArgumentException("Enter an unsigned 64-bit integer seed.");
            var roll = RollWeighted(request.RootElement, temperature, value);
            if (roll.Draft is null) feedback.Text = DescribeWeighted(roll.Result);
            else popup.DialogResult = true;
        }, feedback)));
        content.Children.Add(feedback);
        popup.ShowDialog();
    });

    internal WeightedSceneRoll RollWeighted(JsonElement request, string temperature, ulong seed)
    {
        if (OverCapacity) throw new InvalidOperationException("The scene exceeds the Studio participant limit.");
        var result = weighted.Roll(composer, draft, request, temperature, seed);
        if (result.Draft is null) return result;
        draft = result.Draft;
        status.Text = $"Selected: {result.SelectedId} · {temperature} · seed {seed}";
        Changed();
        return result;
    }

    static string DescribeWeighted(JsonElement result)
    {
        var lines = new List<string> { result.GetProperty("status").GetString()! };
        var candidates = result.GetProperty("candidates").EnumerateArray()
            .ToDictionary(row => row.GetProperty("id").GetString()!, StringComparer.Ordinal);
        foreach (var id in Ids(result, "ranking"))
        {
            var score = candidates[id].GetProperty("breakdown").GetProperty("score").GetDouble();
            lines.Add($"{id} ({score:G6})");
        }
        foreach (var (id, row) in candidates.Where(pair => pair.Value.GetProperty("status").GetString() != "eligible"))
        {
            var reasons = row.GetProperty("reasons").EnumerateArray();
            var diagnostics = row.GetProperty("diagnostics").EnumerateArray();
            lines.Add($"{id}: " + string.Join(", ", reasons.Concat(diagnostics)
                .Select(reason => $"{reason.GetProperty("owner").GetString()}/{reason.GetProperty("field").GetString()} · {reason.GetProperty("code").GetString()}")
                .Distinct(StringComparer.Ordinal)));
        }
        return string.Join(Environment.NewLine, lines);
    }

    void Export() => Run(() =>
    {
        var dialog = new SaveFileDialog { Filter = "Cena JSON|*.json", FileName = "catgirl-scene.json" };
        if (dialog.ShowDialog(this) == true) SceneStore.Write(dialog.FileName, draft.Serialize());
    });

    void Favorite() => Run(() =>
    {
        var content = new StackPanel { Margin = new Thickness(16) };
        var popup = Dialog("Favoritar cena", content);
        var name = Ui.Input("Nome do favorito");
        content.Children.Add(name);
        content.Children.Add(Ui.Button("Salvar cena", click: (_, _) => popup.DialogResult = true));
        if (popup.ShowDialog() == true) store.SaveFavorite(name.Text, draft);
    });

    void OpenFavorite() => Run(() =>
    {
        var choices = store.SavedFavorites().Select(path =>
        {
            var name = Path.GetFileNameWithoutExtension(path);
            return new Choice(path, name.Length > 33 ? name[..^33] : name);
        });
        var content = new StackPanel { Margin = new Thickness(16) };
        var popup = Dialog("Favoritos de cena", content);
        string? path = null;
        content.Children.Add(Pick(choices, null, value => path = value));
        content.Children.Add(Ui.Button("Abrir favorito", click: (_, _) => { if (path is not null) popup.DialogResult = true; }));
        if (popup.ShowDialog() == true && path is not null) Open(SceneDraft.Parse(File.ReadAllText(path)));
    });

    void Variant() => Run(() =>
    {
        var content = new StackPanel { Margin = new Thickness(16) };
        var popup = Dialog("Selecione até duas personagens", content);
        var checks = draft.Characters.Keys.Select(id => new CheckBox { Tag = id, Content = DisplayName(id), Margin = new Thickness(2) }).ToArray();
        foreach (var check in checks) content.Children.Add(check);
        content.Children.Add(Ui.Button("Criar cópia", click: (_, _) =>
        {
            if (checks.Count(c => c.IsChecked == true) <= Generation.SceneCapacity) popup.DialogResult = true;
        }));
        if (popup.ShowDialog() != true) return;
        CreateVariant(checks.Where(c => c.IsChecked == true).Select(c => (string)c.Tag));
    });

    internal void CreateVariant(IEnumerable<string> selectedIds)
    {
        var ids = selectedIds.ToArray();
        if (ids.Length > Generation.SceneCapacity) throw new ArgumentException("Escolha até duas personagens.");
        var copy = EditedDraft(composer.Edit(draft, new { operation = "activate", activeCharacterIds = ids }));
        store.PreserveOriginal(draft);
        Open(copy);
    }

    void Changed()
    {
        Refresh();
        Save();
    }

    void Save()
    {
        if (canSave) Run(() => store.Save(draft));
    }

    internal void Enqueue()
    {
        if (Generation.SceneLimit(composition) is { } failure)
        {
            status.Text = failure;
            return;
        }
        Queue.Add([new BatchJob
        {
            Axis = "scene", Kind = "Cena", Label = $"{draft.ActiveCharacterIds.Count} ativas",
            Selection = composer.Selections.ForScene(draft), Prompt = composition.Text, Scene = composition
        }]);
    }

    void RefreshQueue()
    {
        jobs.ItemsSource = Queue.Jobs.Select(job => $"{job.Number} · {job.Label} · {BatchTile.StateText(job)} {job.Error ?? job.UpscaleWarning}").ToList();
        var waiting = Queue.Jobs.Where(job => job.State == JobState.Waiting).ToList();
        var failed = Queue.Jobs.Where(job => job.State == JobState.Failed).ToList();
        var issue = waiting.Select(job => studio?.JobIssue(job)).FirstOrDefault(reason => reason is not null);
        var retryable = failed.Where(job => studio?.JobIssue(job, retry: true) is null).ToList();
        Ui.SetText(submit, "Gerar lote" + studio?.EstimateSuffix(waiting));
        Ui.SetText(retry, "Tentar falhas" + studio?.EstimateSuffix(retryable));
        submit.IsEnabled = waiting.Count > 0 && issue is null;
        submit.ToolTip = issue;
        retry.IsEnabled = retryable.Count > 0;
        retry.ToolTip = failed.Select(job => studio?.JobIssue(job, retry: true)).FirstOrDefault(reason => reason is not null);
        queueSettings.Text = studio is null ? "" : studio.SettingsSummary + (issue is null ? "" : "\n" + issue);
    }

    string QueueModel => studio?.Model ?? Pricing.Models.Keys.First();
    string QueueQuality => studio?.Quality ?? "medium";

    void Run(Action operation, TextBlock? feedback = null)
    {
        try { operation(); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException)
        {
            (feedback ?? status).Text = e.Message;
        }
    }
}
