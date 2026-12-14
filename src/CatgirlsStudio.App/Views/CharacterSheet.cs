using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.App.Views;

internal interface ISyncView
{
    void Sync();
}

/// <summary>The character sheet: one row per variable the prompt reaches, grouped like the
/// catalog, with the outfit editor in "Roupa". Rows are rebuilt only when the set of fields
/// changes (a new pose, a piece that opens other fields); otherwise they update in place.
/// When the card is wide enough the groups sit in two blocks side by side, the character on the
/// left and the outfit onwards on the right, each scrolling on its own.</summary>
internal sealed class CharacterSheet : UserControl
{
    /// <summary>Card width from which the sheet splits in two blocks.</summary>
    const double TwoBlocksFrom = 960;
    /// <summary>The first group of the right-hand block.</summary>
    const string RightFrom = "Roupa";

    readonly Workbench wb;
    readonly Predicate<string> include;
    readonly Func<IReadOnlySet<string>> reachable;
    readonly bool sceneCharacter;
    readonly bool sceneFields;
    readonly StackPanel left = new(), right = new();
    readonly ScrollViewer leftScroll, rightScroll;
    readonly ColumnDefinition gap = new() { Width = new GridLength(0) }, rightColumn = new() { Width = new GridLength(0) };
    readonly List<(string Group, TextBlock Legend, List<UIElement> Rows)> groups = [];
    List<string> shown = [];
    Catalog? shownCatalog;
    readonly List<ISyncView> rows = [];
    bool twoBlocks;

    /// <summary>For the self-test: whether the groups sit in two blocks right now.</summary>
    internal bool TwoBlocks => twoBlocks;

    /// <summary>For the self-test: the drop-down of a single-choice field on screen.</summary>
    internal ComboBox? ComboFor(string key) => rows.OfType<SingleField>().FirstOrDefault(f => f.Key == key)?.Combo;

    public CharacterSheet(Workbench wb, string title = "Personagem e cena",
        Predicate<string>? include = null, Func<IReadOnlySet<string>>? reachable = null, bool sceneCharacter = false, bool sceneFields = false)
    {
        this.wb = wb;
        this.include = include ?? (_ => true);
        this.reachable = reachable ?? (() => wb.Result.Used);
        this.sceneCharacter = sceneCharacter;
        this.sceneFields = sceneFields;
        var head = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(Ui.Text(title, "H2"));
        var hint = Ui.Text("sorteia ou trava cada campo pelos botões à direita", "Small", new Thickness(12, 4, 0, 0));
        head.Children.Add(hint);

        leftScroll = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 10, 0) };
        rightScroll = new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 10, 0), Visibility = Visibility.Collapsed };
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(gap);
        body.ColumnDefinitions.Add(rightColumn);
        Grid.SetColumn(rightScroll, 2);
        body.Children.Add(leftScroll);
        body.Children.Add(rightScroll);

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(body, 1);
        grid.Children.Add(head);
        grid.Children.Add(body);
        Content = grid;

        SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width >= TwoBlocksFrom != twoBlocks) Place();
        };
        wb.Changed += Sync;
        Sync();
    }

    void Sync()
    {
        var used = reachable();
        var desired = new List<string>();
        foreach (var group in wb.Catalog.Groups)
        {
            var names = wb.Catalog.Vars.Values
                .Where(field => include(field.Key) && (sceneCharacter && BodyMorphology.IsField(field.Key)
                    ? group == BodyMorphology.Group
                    : field.Group == group && (sceneFields && field.Key == "composition" ||
                        !field.SceneOnly && used.Contains(field.Key))))
                .Select(field => field.Key).ToList();
            if (group == "Roupa" && used.Contains(OutfitEngine.Var) && include(OutfitEngine.Var)) names.Insert(0, OutfitEngine.Var);
            if (names.Count == 0) continue;
            desired.Add("#" + group);
            desired.AddRange(names);
        }
        if (ReferenceEquals(shownCatalog, wb.Catalog) && desired.SequenceEqual(shown))
        {
            foreach (var r in rows) r.Sync();
            return;
        }
        rows.Clear();
        groups.Clear();
        foreach (var key in desired)
        {
            if (key.StartsWith('#'))
            {
                groups.Add((key[1..], new TextBlock { Text = key[1..].ToUpperInvariant(), Style = Ui.Style("Legend") }, []));
                continue;
            }
            ISyncView row = key == OutfitEngine.Var ? new OutfitEditor(wb) :
                wb.Catalog.Vars[key].Multi ? new MultiField(wb, wb.Catalog.Vars[key]) :
                new SingleField(wb, wb.Catalog.Vars[key], sceneCharacter && BodyMorphology.IsField(key), sceneFields);
            rows.Add(row);
            groups[^1].Rows.Add((UIElement)row);
        }
        shown = desired;
        shownCatalog = wb.Catalog;
        Place();
    }

    /// <summary>Puts the groups in one block or two, keeping each block's scroll position.</summary>
    void Place()
    {
        twoBlocks = ActualWidth >= TwoBlocksFrom;
        var (leftOffset, rightOffset) = (leftScroll.VerticalOffset, rightScroll.VerticalOffset);
        left.Children.Clear();
        right.Children.Clear();
        var split = groups.FindIndex(g => g.Group == RightFrom);
        if (split <= 0) split = (groups.Count + 1) / 2; // no outfit group: halve the list
        for (var i = 0; i < groups.Count; i++)
        {
            var into = twoBlocks && i >= split ? right : left;
            var (_, legend, groupRows) = groups[i];
            legend.Margin = new Thickness(0, into.Children.Count == 0 ? 4 : 18, 0, 10);
            into.Children.Add(legend);
            foreach (var r in groupRows) into.Children.Add(r);
        }
        gap.Width = new GridLength(twoBlocks ? 22 : 0);
        rightColumn.Width = twoBlocks ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        rightScroll.Visibility = twoBlocks ? Visibility.Visible : Visibility.Collapsed;
        leftScroll.ScrollToVerticalOffset(leftOffset);
        rightScroll.ScrollToVerticalOffset(rightOffset);
    }

    /// <summary>A closed drop-down passes the mouse wheel on, so scrolling the sheet never changes a field.</summary>
    public static void PassWheel(ComboBox c)
    {
        c.PreviewMouseWheel += (_, e) =>
        {
            if (c.IsDropDownOpen) return;
            e.Handled = true;
            var parent = VisualTreeHelper.GetParent(c) as UIElement;
            parent?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = c });
        };
    }
}

/// <summary>A single-choice field: option list (or a typed "Personalizado" value), dice and lock.</summary>
internal sealed class SingleField : ContentControl, ISyncView
{
    readonly Workbench wb;
    readonly VarDef def;
    readonly ComboBox combo;
    readonly TextBox custom;
    readonly Button dice;
    readonly ToggleButton lockButton;
    readonly TextBlock label;
    readonly bool sceneMorphology;
    bool syncing;

    internal string Key => def.Key;
    internal ComboBox Combo => combo;

    public SingleField(Workbench wb, VarDef def, bool sceneMorphology = false, bool sceneFields = false)
    {
        this.wb = wb;
        this.def = def;
        this.sceneMorphology = sceneMorphology;
        const string typed = "Personalizado (escrever em inglês)…";
        if (def.IsColor)
        {
            // swatches, a picked color and "Outra cor…", then the typed text like any field
            combo = Ui.ColorCombo(def.Options, picker: true);
            combo.Items.Add(new ComboBoxItem { Content = typed, Tag = PromptEngine.Custom });
        }
        else
        {
            var items = def.Options.Cast<object>();
            if (!def.SceneOnly) items = items.Append(PromptEngine.Custom);
            combo = Ui.Combo(items, o => o is OptionDef d ? (sceneFields ? d.Field("sceneLabel") : null) ?? d.Pt : typed,
                Ui.GroupsOf(def.Options));
        }
        CharacterSheet.PassWheel(combo);
        combo.SelectionChanged += (_, _) =>
        {
            if (syncing || combo.SelectedItem is not ComboBoxItem item) return;
            if (item.Tag == Ui.PickColor)
            {
                Ui.PickInto(combo, def.Label, Ui.HexOf(def.Options, wb.Sel.Values.GetValueOrDefault(def.Key) ?? def.Default), hex => wb.SetValue(def.Key, hex), Sync);
                return;
            }
            if (item.Tag is string s && ColorWords.IsHex(s)) return; // the picked color, already set
            wb.SetValue(def.Key, item.Tag is OptionDef o ? o.Id : PromptEngine.Custom);
            if (item.Tag is string) Dispatcher.BeginInvoke(() => custom!.Focus());
        };
        custom = Ui.Input("ex.: " + Cut((def.Find(def.Default) ?? def.Options[0]).En, 60));
        custom.FontFamily = Ui.Res<FontFamily>("MonoFont");
        custom.Margin = new Thickness(0, 6, 0, 0);
        custom.TextChanged += (_, _) => { if (!syncing) wb.SetCustom(def.Key, custom.Text); };

        dice = Ui.Icon(Ui.IconDice, "Sortear " + def.Label.ToLowerInvariant(), (_, _) => wb.Randomize(def.Key));
        lockButton = Ui.LockToggle("Travar: não muda ao trocar de pose nem ao sortear");
        lockButton.Click += (_, _) => wb.ToggleLock(def.Key);
        var grid = Ui.Row(def.Label, new StackPanel { Children = { combo, custom } }, dice, lockButton);
        label = (TextBlock)grid.Children[0];
        Content = grid;
        Sync();
    }

    static string Cut(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    public void Sync()
    {
        syncing = true;
        var value = wb.Sel.Values.GetValueOrDefault(def.Key);
        var isCustom = value == PromptEngine.Custom;
        var picked = def.IsColor && ColorWords.IsHex(value);
        Ui.ShowPicked(combo, picked ? value : null);
        Ui.Select(combo, t => isCustom ? t is string s && s == PromptEngine.Custom
            : picked ? t is string h && h == value
            : t is OptionDef o && o.Id == (def.Find(value)?.Id ?? def.Default));
        custom.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
        var text = wb.Sel.Custom.GetValueOrDefault(def.Key) ?? "";
        if (custom.Text != text) custom.Text = text;
        var locked = sceneMorphology ? wb.Engine.SelectionRules.IsLocked(wb.Locks, def.Key) : wb.Locks.Contains(def.Key);
        if (sceneMorphology) dice.IsEnabled = !locked;
        lockButton.IsChecked = locked;
        label.Foreground = locked ? Ui.Res<Brush>("Accent") : Ui.Res<Brush>("Muted");
        syncing = false;
    }
}

/// <summary>A multi-choice field (accessories): pill chips; options sharing a slot exclude each other.</summary>
internal sealed class MultiField : ContentControl, ISyncView
{
    readonly Workbench wb;
    readonly VarDef def;
    readonly WrapPanel chips = new() { Margin = new Thickness(0, 2, 0, 0) };
    readonly ToggleButton lockButton;

    public MultiField(Workbench wb, VarDef def)
    {
        this.wb = wb;
        this.def = def;
        foreach (var o in def.Options)
        {
            var chip = Ui.Chip(o.Pt);
            chip.Tag = o;
            chip.Click += (_, _) => wb.ToggleOption(def.Key, o);
            chips.Children.Add(chip);
        }
        var dice = Ui.Icon(Ui.IconDice, "Sortear " + def.Label.ToLowerInvariant(), (_, _) => wb.Randomize(def.Key));
        lockButton = Ui.LockToggle("Travar: não muda ao trocar de pose nem ao sortear");
        lockButton.Click += (_, _) => wb.ToggleLock(def.Key);
        Content = Ui.Row(def.Label, chips, dice, lockButton);
        Sync();
    }

    public void Sync()
    {
        var on = wb.Sel.Lists.GetValueOrDefault(def.Key) ?? [];
        foreach (ToggleButton c in chips.Children) c.IsChecked = on.Contains(((OptionDef)c.Tag).Id);
        lockButton.IsChecked = wb.Locks.Contains(def.Key);
    }
}
