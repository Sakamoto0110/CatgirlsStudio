using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CatgirlStudio.App.Studio;
using CatgirlStudio.Core;
using Microsoft.Win32;

namespace CatgirlStudio.App.Views;

internal sealed class SceneWindow : Window
{
    private sealed record Choice(string? Id, string Label);
    readonly SceneComposer composer;
    readonly SceneStore store = new();
    readonly Generation generation;
    readonly Workbench sceneEditor;
    readonly Workbench characterEditor;
    readonly StackPanel activation = new(), sceneExtra = new(), characterExtra = new(), interactions = new();
    readonly TextBox preview = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 180 };
    readonly TextBox diagnostics = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 115 };
    readonly TextBlock status = Ui.Text("", "Small");
    readonly StackPanel controls = new() { Orientation = Orientation.Horizontal };
    readonly ListBox jobs = new() { Height = 125 };
    readonly Tabs tabs;
    readonly Button enqueue, submit, variant;
    readonly List<string> preferred = [];
    SceneDraft draft;
    SceneComposition composition;
    string? selected;
    bool syncing;
    bool canSave = true;

    internal BatchQueue Queue { get; }
    internal SceneDraft Draft => draft;
    internal SceneComposition Composition => composition;
    internal bool OverCapacity => draft.ActiveCharacterIds.Count > Generation.SceneCapacity;

    internal SceneWindow(Window owner, SceneComposer composer, Generation generation)
    {
        Owner = owner;
        this.composer = composer;
        this.generation = generation;
        Queue = new(generation);
        Title = "Catgirl Studio · Cenas 2.5";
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
        RestoreActiveOrder();
        selected = preferred.FirstOrDefault();
        composition = composer.Build(draft);
        var engine = composer.Selections.Engine;
        sceneEditor = new(engine, transient: true);
        characterEditor = new(engine, transient: true);
        sceneEditor.Changed += () => EditorChanged(scene: true);
        characterEditor.Changed += () => EditorChanged(scene: false);
        var sceneSheet = new CharacterSheet(sceneEditor, "Campos da cena", SceneSelections.IsGlobal, () => composition.SceneFields);
        var characterSheet = new CharacterSheet(characterEditor, "Personagem selecionada", key => !SceneSelections.IsGlobal(key),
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
        enqueue = Ui.Button("Enfileirar cena", click: (_, _) => Enqueue());
        submit = Ui.Button("Gerar lote", click: (_, _) => Queue.Start(Pricing.Models.Keys.First(), "medium"));
        var actions = new WrapPanel();
        actions.Children.Add(enqueue);
        actions.Children.Add(submit);
        actions.Children.Add(Ui.Button("Pausar fila", click: (_, _) => Queue.Stop()));
        actions.Children.Add(Ui.Button("Tentar falhas", click: (_, _) => Queue.RetryFailed(Pricing.Models.Keys.First(), "medium")));
        actions.Children.Add(Ui.Button("Copiar prompt", click: (_, _) => Clipboard.SetText(composition.Text)));

        var right = new DockPanel { Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        DockPanel.SetDock(jobs, Dock.Bottom);
        DockPanel.SetDock(diagnostics, Dock.Bottom);
        right.Children.Add(actions);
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
        Closing += (_, e) =>
        {
            if (Queue.Busy && owner.IsVisible)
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
    static IEnumerable<Choice> Choices(IEnumerable<SceneDefinition> options) =>
        new[] { new Choice(null, "Nenhuma") }.Concat(options.Select(option => new Choice(option.Id, option.Label)));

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
            SceneSelections.CaptureScene(draft, sceneEditor.Sel, composer.Selections.ForScene(draft));
            ReplaceLocks(draft.Scene.Locks, sceneEditor.Locks);
        }
        else if (selected is not null)
        {
            var actor = draft.Characters[selected];
            SceneSelections.CaptureCharacter(actor, characterEditor.Sel, composer.Selections.ForCharacter(draft, selected));
            ReplaceLocks(actor.Locks, characterEditor.Locks);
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

    static void ReplaceLocks(HashSet<string> locks, HashSet<string> editor)
    {
        // Keep imported lock names while applying edits made through the existing field controls.
        locks.RemoveWhere(key => !editor.Contains(key.StartsWith("attributes.", StringComparison.Ordinal) ? key[11..] : key));
        foreach (var key in editor)
            if (!locks.Contains("attributes." + key)) locks.Add(key);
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
                Ui.Button("Inverter ordem", click: (_, _) => Run(() =>
                {
                    draft.ActiveCharacterIds.Reverse();
                    RememberActive();
                    Changed();
                }))));
            if (count == 2) activation.Children.Add(Ui.Text("Ao reduzir para uma, a personagem em edição permanece ativa.", "Small"));
            var query = Ui.Input("Alias ou ID completo");
            activation.Children.Add(Ui.Row("Localizar", query, Ui.Button("Selecionar", click: (_, _) => Run(() =>
            {
                var matches = draft.ResolveAlias(query.Text);
                if (matches.Count != 1 || !draft.ActiveCharacterIds.Contains(matches[0]))
                {
                    status.Text = matches.Count > 1 ? "Alias ambíguo. Use o ID: " + string.Join(", ", matches) : "Sem personagem ativa correspondente.";
                    return;
                }
                selected = matches[0];
                Refresh();
            }))));
        }
        if (draft.Characters.Count > count)
        {
            activation.Children.Add(Row("Reativar ou trocar", Pick(Participants(
                draft.Characters.Keys.Where(id => !draft.ActiveCharacterIds.Contains(id))), null, id =>
                {
                    if (id is null) return;
                    var ids = draft.ActiveCharacterIds.ToList();
                    if (ids.Count == 2) ids[ids.IndexOf(selected!)] = id;
                    else ids.Add(id);
                    draft.SetActive(ids);
                    selected = id;
                    RememberActive();
                    Changed();
                })));
        }
    }

    internal void SetCount(int count)
    {
        if (OverCapacity || count is < 0 or > Generation.SceneCapacity) return;
        var ids = draft.ActiveCharacterIds.ToList();
        if (count < ids.Count)
        {
            RememberActive();
            ids = count == 0 ? [] : [selected ?? ids[0]];
        }
        else if (count > ids.Count)
        {
            foreach (var id in preferred.Concat(draft.Characters.Keys).Distinct().Where(id => draft.Characters.ContainsKey(id)))
                if (ids.Count < count && !ids.Contains(id)) ids.Add(id);
            while (ids.Count < count)
            {
                composer.Selections.AddCharacter(draft);
                ids.Add(draft.ActiveCharacterIds[^1]);
            }
            ids = ids.OrderBy(id => preferred.Contains(id) ? preferred.IndexOf(id) : int.MaxValue).ToList();
        }
        draft.SetActive(ids);
        if (count == 2 || preferred.Count == 0) RememberActive();
        Changed();
    }

    void RememberActive()
    {
        preferred.Clear();
        preferred.AddRange(draft.ActiveCharacterIds);
        (draft.Scene.Extensions ??= new(StringComparer.Ordinal))["studioActiveOrder"] =
            JsonSerializer.SerializeToElement(preferred);
    }

    void RestoreActiveOrder()
    {
        preferred.Clear();
        if (draft.Scene.Extensions?.TryGetValue("studioActiveOrder", out var order) == true && order.ValueKind == JsonValueKind.Array)
            preferred.AddRange(order.EnumerateArray().Where(id => id.ValueKind == JsonValueKind.String)
                .Select(id => id.GetString()!).Where(draft.Characters.ContainsKey).Distinct());
        if (preferred.Count == 0) preferred.AddRange(draft.ActiveCharacterIds);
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
        sceneExtra.Children.Add(Row("Preset de cena", Pick(composer.Catalog.ScenePresets.Select(p => new Choice(p.Id, p.Id)), null, id =>
        {
            if (id is null) return;
            var preset = composer.Catalog.ScenePresets.Single(p => p.Id == id);
            foreach (var (key, value) in preset.Scene.Attributes)
                if (SceneSelections.IsGlobal(key) && !SceneSelections.IsLocked(draft.Scene.Locks, key))
                    draft.Scene.Attributes[key] = value.Clone();
            Changed();
        })));
        if (draft.ActiveCharacterIds.Count == 0) return;
        foreach (var field in new[] { "focus", "camera", "format" })
        {
            var options = new List<Choice> { new(null, "Automático"), new("scene", "Somente o ambiente") };
            options.AddRange(Participants(draft.ActiveCharacterIds).Select(x => new Choice("c:" + x.Id, x.Label)));
            options.AddRange(draft.Interactions.Where(r => draft.ActiveCharacterIds.Contains(r.SourceId) &&
                draft.ActiveCharacterIds.Contains(r.TargetId)).Select(r => new Choice("i:" + r.Id, $"{DisplayName(r.SourceId)} → {DisplayName(r.TargetId)}")));
            var target = draft.Scene.Targets.GetValueOrDefault(field);
            var current = target is { Kind: "scene" } ? "scene" :
                target?.Id is { } id ? (target.Kind == "character" ? "c:" : "i:") + id : null;
            sceneExtra.Children.Add(Row("Alvo · " + composer.Selections.Engine.Catalog.Vars[field].Label, Pick(options, current, value =>
            {
                if (value is null) draft.Scene.Targets.Remove(field);
                else if (value == "scene") draft.Scene.Targets[field] = new("scene");
                else draft.Scene.Targets[field] = new(value[0] == 'c' ? "character" : "interaction", value[2..]);
                Changed();
            })));
        }
    }

    void RebuildCharacter()
    {
        characterExtra.Children.Clear();
        if (selected is null || !draft.Characters.TryGetValue(selected, out var actor)) return;
        var characterId = selected;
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
            composer.Selections.Engine.Catalog.Prefabs.Select(p => new Choice(p.Id, p.Name)), actor.Pose?.PrefabId, id =>
            {
                if (id is null) return;
                composer.Selections.ApplyPreset(draft, characterId, id);
                Changed();
            })));
        var action = Pick(Choices(composer.Catalog.Actions), actor.Action?.ActionId, id =>
        {
            (actor.Action ??= new()).Select(id);
            Promote();
            Changed();
        });
        action.Name = "SceneAction";
        action.IsEnabled = !SceneSelections.IsLocked(actor.Locks, "action.actionId") &&
            !SceneSelections.IsLocked(actor.Locks, "action.action2Id");
        characterExtra.Children.Add(Ui.Row("Ação", action, LockAction(actor, "action.actionId")));
        var allowed = composer.Catalog.Actions.FirstOrDefault(x => x.Id == actor.Action?.ActionId)?.AllowedAction2Ids ?? [];
        if (allowed.Length > 0)
        {
            var complement = Pick(Choices(composer.Catalog.Action2.Where(x => allowed.Contains(x.Id))),
                actor.Action?.Action2Id, id => { actor.Action!.SelectComplement(id); Promote(); Changed(); });
            complement.Name = "SceneAction2";
            complement.IsEnabled = !SceneSelections.IsLocked(actor.Locks, "action.action2Id");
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
        if (draft.Characters.Count > 1)
            characterExtra.Children.Add(Ui.Button("Copiar traços de…", click: (_, _) => Run(() => CopyTraits(characterId))));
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

    void Promote()
    {
        if (draft.Legacy is { Compatibility: true } legacy) draft.Legacy = legacy with { Compatibility = false };
    }

    void RebuildInteractions()
    {
        interactions.Children.Clear();
        var ids = draft.ActiveCharacterIds;
        if (ids.Count == 2 && composer.Catalog.InteractionTypes.Length > 0)
        {
            string source = ids[0], target = ids[1], type = composer.Catalog.InteractionTypes.First().Id;
            interactions.Children.Add(Row("Origem", Pick(Participants(ids), source, id => source = id!)));
            interactions.Children.Add(Row("Alvo", Pick(Participants(ids), target, id => target = id!)));
            interactions.Children.Add(Row("Interação", Pick(
                composer.Catalog.InteractionTypes.Select(x => new Choice(x.Id, x.Label)), type, id => type = id!)));
            interactions.Children.Add(Ui.Button("Criar interação", click: (_, _) => Run(() =>
            {
                if (source == target) throw new ArgumentException("Escolha participantes distintos.");
                draft.Interactions.Add(new() { Id = Guid.NewGuid().ToString("N"), SourceId = source, TargetId = target, TypeId = type });
                Changed();
            })));
        }
        foreach (var relation in draft.Interactions)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            panel.Children.Add(Ui.Text($"{DisplayName(relation.SourceId)} → {DisplayName(relation.TargetId)} · {relation.Id}", "Small"));
            panel.Children.Add(Row("Origem", Pick(Participants(ids.Append(relation.SourceId).Distinct()), relation.SourceId, id =>
            {
                if (id is null || id == relation.TargetId) throw new ArgumentException("Escolha participantes distintos.");
                relation.SourceId = id;
                Changed();
            })));
            panel.Children.Add(Row("Alvo", Pick(Participants(ids.Append(relation.TargetId).Distinct()), relation.TargetId, id =>
            {
                if (id is null || id == relation.SourceId) throw new ArgumentException("Escolha participantes distintos.");
                relation.TargetId = id;
                Changed();
            })));
            var types = composer.Catalog.InteractionTypes.Select(x => new Choice(x.Id, x.Label));
            var typeChoice = Pick(types, relation.TypeId, id => { relation.SelectType(id!); Promote(); Changed(); });
            typeChoice.Name = "InteractionType";
            panel.Children.Add(Row("Tipo", typeChoice));
            var allowed = composer.Catalog.InteractionTypes.FirstOrDefault(x => x.Id == relation.TypeId)?.AllowedResponseIds ?? [];
            var options = Choices(composer.Catalog.ResponseTypes.Where(r => allowed.Contains(r.Id)));
            var response = Pick(options, relation.Response?.TypeId, id => { relation.SelectResponse(id); Changed(); });
            response.Name = "InteractionResponse";
            response.IsEnabled = ids.Contains(relation.SourceId) && ids.Contains(relation.TargetId) && allowed.Length > 0;
            panel.Children.Add(Row($"Resposta de {DisplayName(relation.TargetId)}", response));
            panel.Children.Add(Ui.Button("Remover interação", click: (_, _) => Run(() => { draft.Interactions.Remove(relation); Changed(); })));
            interactions.Children.Add(Ui.Card(panel));
        }
    }

    void CopyTraits(string target)
    {
        var source = draft.Characters.Keys.First(id => id != target);
        var content = new StackPanel { Margin = new Thickness(16) };
        var popup = Dialog("Copiar traços", content);
        content.Children.Add(Row("Origem", Pick(Participants(draft.Characters.Keys.Where(id => id != target)), source, id => source = id!)));
        content.Children.Add(Ui.Text("Destino · " + DisplayName(target), "Small"));
        var checks = composer.Selections.Engine.Catalog.SceneIdentityVars.Select(field =>
            new CheckBox { Content = field.Label, Tag = field.Key, Margin = new Thickness(4) }).ToArray();
        foreach (var check in checks) content.Children.Add(check);
        content.Children.Add(Ui.Button("Copiar selecionados", click: (_, _) => popup.DialogResult = true));
        if (popup.ShowDialog() != true) return;
        var copied = composer.Selections.CopyAppearance(draft, source, target,
            checks.Where(c => c.IsChecked == true).Select(c => (string)c.Tag));
        status.Text = $"{copied.Count} campos copiados. Os campos travados foram mantidos.";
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
        RestoreActiveOrder();
        selected = draft.ActiveCharacterIds.FirstOrDefault();
        Changed();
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
        var copy = draft.Clone();
        copy.SetActive(ids);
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
        jobs.ItemsSource = Queue.Jobs.Select(job => $"{job.Number} · {job.Label} · {job.State} {job.Error}").ToList();
        submit.IsEnabled = Queue.Count(JobState.Waiting) > 0;
    }

    void Run(Action operation)
    {
        try { operation(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException)
        {
            status.Text = e.Message;
        }
    }
}
