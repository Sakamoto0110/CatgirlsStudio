using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CatgirlsStudio.App.Studio;
using CatgirlsStudio.App.Theme;

namespace CatgirlsStudio.App.Views;

/// <summary>
/// The batch window. Left: how to generate (new images, or edits of the image chosen in the
/// studio), what changes, and which values; each "Adicionar" puts those variations in the queue.
/// Right: the queue as a contact sheet with each variation's state, the details of the selected
/// one, and the button that sends the batch with its estimated cost. Closing only hides the
/// window, so a batch keeps running behind the studio.
/// </summary>
internal sealed class BatchWindow : Window
{
    readonly Workbench wb;
    readonly StudioPanel studio;
    readonly BatchQueue queue;
    readonly ImageStore store;

    // ---- builder (left)
    readonly RadioButton newMode, editMode;
    readonly TextBlock modeHint = Ui.Text("", "Small", new Thickness(0, 8, 0, 0));
    readonly Border startPicture;
    readonly Image startImage = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock startTitle = new() { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock startInfo = Ui.Text("", "Small", new Thickness(0, 2, 0, 0));
    readonly TextBlock startNote = Ui.Text("", "Small", new Thickness(0, 8, 0, 0));
    readonly List<RadioButton> axisButtons = [];
    readonly TextBlock pickedText = Ui.Text("", "Label");
    readonly StackPanel quickPicks = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    readonly StackPanel options = new();
    readonly Button add, addAsIs;
    readonly TextBlock builderSay = Ui.Text("", "Small", new Thickness(0, 10, 0, 0));
    readonly Dictionary<string, List<string>> picks = [];
    string axis = Variants.Expression;
    int copies = 3;
    string optionsKey = "";

    // ---- queue (right)
    readonly TextBlock queueInfo = Ui.Text("", "Small", new Thickness(12, 4, 0, 0));
    readonly Button clear;
    readonly WrapPanel tiles = new() { Margin = new Thickness(0, 4, 0, 0) };
    readonly ScrollViewer tilesScroll;
    readonly StackPanel emptyState;
    readonly Dictionary<BatchJob, BatchTile> tileOf = [];
    BatchJob? selected;

    // ---- details of the selected job
    readonly TextBlock detailHint = Ui.Text("Clique numa variação para ver o prompt e o que dá para fazer com ela. Duplo clique abre a imagem pronta.", "Small");
    readonly Grid detailBody;
    readonly Button promptSize = Ui.Button("Expandir");
    readonly TextBlock runNote = Ui.Text("", "Small", new Thickness(0, 0, 0, 8));
    readonly Grid sheet;
    readonly RowDefinition sheetRow, detailsRow;
    bool expanded;
    readonly TextBlock detailTitle = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock detailState = new() { FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock detailMeta = Ui.Text("", "Small", new Thickness(0, 3, 0, 0));
    readonly TextBlock detailError = Ui.Text("", "Small", new Thickness(0, 8, 0, 0));
    readonly TextBlock detailPromptLabel = Ui.Text("", "Label", new Thickness(0, 8, 0, 5));
    readonly TextBox detailPrompt = new() { Style = Ui.Style("Code"), Height = 72, FontSize = 12 };
    readonly WrapPanel detailActions = new() { Margin = new Thickness(0, 10, 0, -8) };
    readonly Border details;

    // ---- footer
    readonly TextBlock sumTitle = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock sumInfo = new() { FontSize = 12, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    // done in accent, failed in red, side by side on one track
    readonly Border progress = new() { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 0, 12), ClipToBounds = true };
    readonly Border progressDone = new(), progressFailed = new();
    readonly Button stop, run;
    Action? runAction;

    readonly DispatcherTimer ticker = new() { Interval = TimeSpan.FromSeconds(1) };
    bool closeForGood;

    public BatchWindow(Window owner, Workbench wb, StudioPanel studio)
    {
        this.wb = wb;
        this.studio = studio;
        queue = studio.Batch;
        store = studio.Gen.Store;

        Owner = owner;
        Title = "Lote de imagens · Catgirls Studio" + (studio.Fake ? " · modo de teste" : "");
        Width = Math.Min(1240, SystemParameters.WorkArea.Width - 40);
        Height = Math.Min(900, SystemParameters.WorkArea.Height - 40);
        MinWidth = 1000;
        MinHeight = 660;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Ui.Res<Brush>("Bg");
        Foreground = Ui.Res<Brush>("Ink");
        FontFamily = Ui.Res<FontFamily>("UiFont");
        FontSize = 13;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Resources/neko-purple-light.ico"));
        SourceInitialized += (_, _) => ThemeColors.DarkTitleBar(this);
        foreach (var t in new[] { startTitle, detailTitle, sumTitle }) t.Foreground = Ui.Res<Brush>("Ink");
        sumInfo.Foreground = Ui.Res<Brush>("Muted");
        detailError.Foreground = Ui.Res<Brush>("Error");

        // ------------------------------------------------------------ header
        var header = new StackPanel { Margin = new Thickness(26, 18, 26, 14) };
        header.Children.Add(Ui.Text("Lote de imagens", "Title"));
        header.Children.Add(Ui.Text("A mesma personagem em várias variações. Cada imagem é salva na galeria assim que fica pronta; se uma falhar, as outras seguem.", "Small", new Thickness(0, 3, 0, 0)));

        // ------------------------------------------------------------ builder
        var modeGroup = "mode-" + Guid.NewGuid().ToString("N");
        newMode = new RadioButton { Content = "Imagens novas", GroupName = modeGroup, Style = Ui.Style("Segment"), IsChecked = true };
        editMode = new RadioButton { Content = "Ajustes da imagem escolhida", GroupName = modeGroup, Style = Ui.Style("Segment") };
        newMode.Checked += (_, _) => RenderBuilder();
        editMode.Checked += (_, _) => RenderBuilder();
        var modeBar = new Border { Style = Ui.Style("SegmentBar"), Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { newMode, editMode } } };

        startPicture = new Border
        {
            Width = 42,
            Height = 56,
            CornerRadius = new CornerRadius(8),
            Background = Ui.Res<Brush>("Surface3"),
            Margin = new Thickness(0, 0, 12, 0),
            Child = startImage,
            Clip = new RectangleGeometry(new Rect(0, 0, 42, 56), 8, 8)
        };
        var startText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { startTitle, startInfo } };
        var startRow = new DockPanel();
        DockPanel.SetDock(startPicture, Dock.Left);
        startRow.Children.Add(startPicture);
        startRow.Children.Add(startText);
        var startCard = new Border
        {
            Background = Ui.Res<Brush>("Surface2"),
            BorderBrush = Ui.Res<Brush>("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 10, 12, 10),
            Child = startRow
        };

        var axisGroup = "axis-" + Guid.NewGuid().ToString("N");
        var axisBar = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (id, name) in Variants.Axes)
        {
            var r = new RadioButton { Content = name, Tag = id, GroupName = axisGroup, Style = Ui.Style("Segment"), IsChecked = id == axis };
            r.Checked += (_, _) => { axis = id; builderSay.Text = ""; RenderOptions(); };
            axisButtons.Add(r);
            axisBar.Children.Add(r);
        }

        var pickHead = new DockPanel { Margin = new Thickness(0, 14, 0, 10), LastChildFill = false };
        DockPanel.SetDock(quickPicks, Dock.Right);
        pickHead.Children.Add(quickPicks);
        pickHead.Children.Add(pickedText);

        var optionsScroll = new ScrollViewer { Content = options, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 8, 0) };

        add = Ui.IconTextButton(Ui.IconAdd, "Adicionar à fila", click: (_, _) => AddPicked(), style: "Soft");
        add.Margin = new Thickness(0);
        addAsIs = Ui.Button("Adicionar como está", click: (_, _) => AddAsIs());
        addAsIs.Margin = new Thickness(8, 0, 0, 0);
        var addRow = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        addRow.ColumnDefinitions.Add(new ColumnDefinition());
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(addAsIs, 1);
        addRow.Children.Add(add);
        addRow.Children.Add(addAsIs);

        var builder = Ui.Rows(
            (Ui.Text("Montar variações", "H2"), GridLength.Auto),
            (Legend("Como gerar"), GridLength.Auto), (modeBar, GridLength.Auto), (modeHint, GridLength.Auto),
            (Legend("Parte de"), GridLength.Auto), (startCard, GridLength.Auto), (startNote, GridLength.Auto),
            (Legend("O que muda"), GridLength.Auto), (new Border { Style = Ui.Style("SegmentBar"), Child = axisBar }, GridLength.Auto),
            (pickHead, GridLength.Auto), (optionsScroll, new GridLength(1, GridUnitType.Star)),
            (addRow, GridLength.Auto), (builderSay, GridLength.Auto));

        // ------------------------------------------------------------ queue
        clear = Ui.Button("Limpar fila", click: (_, _) => ClearQueue());
        clear.Style = Ui.Style("Mini");
        clear.ToolTip = "Tira da lista tudo que não está gerando agora. As imagens prontas continuam na galeria.";
        var queueHead = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(clear, Dock.Right);
        queueHead.Children.Add(clear);
        queueHead.Children.Add(Ui.Text("Fila", "H2"));
        queueHead.Children.Add(queueInfo);

        tilesScroll = new ScrollViewer { Content = tiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var emptyTitle = Ui.Text("A fila está vazia", "H2", new Thickness(0, 14, 0, 6));
        emptyTitle.HorizontalAlignment = HorizontalAlignment.Center;
        var emptyText = Ui.Text("Escolha à esquerda o que muda entre as imagens e clique em Adicionar. Aqui aparece cada variação antes de você gerar.", "Small");
        emptyText.TextAlignment = TextAlignment.Center;
        emptyState = new StackPanel
        {
            MaxWidth = 360,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Ui.Glyph(Ui.IconLayers, 36, "Subtle"), emptyTitle, emptyText }
        };
        sheet = new Grid();
        sheet.Children.Add(tilesScroll);
        sheet.Children.Add(emptyState);

        var detailHead = new DockPanel();
        DockPanel.SetDock(detailState, Dock.Right);
        detailHead.Children.Add(detailState);
        detailHead.Children.Add(detailTitle);
        promptSize.Style = Ui.Style("Mini");
        promptSize.Click += (_, _) => { expanded = !expanded; RenderDetails(); };
        DockPanel.SetDock(promptSize, Dock.Right);
        var promptHeader = new DockPanel { Children = { promptSize, detailPromptLabel } };
        detailBody = Ui.Rows((detailHead, GridLength.Auto), (detailMeta, GridLength.Auto),
            (detailError, GridLength.Auto), (promptHeader, GridLength.Auto),
            (detailPrompt, new GridLength(1, GridUnitType.Star)), (detailActions, GridLength.Auto));
        details = new Border
        {
            Background = Ui.Res<Brush>("Surface2"),
            BorderBrush = Ui.Res<Brush>("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 12, 16, 14),
            Margin = new Thickness(0, 6, 0, 0),
            Child = new Grid { Children = { detailHint, detailBody } }
        };

        progress.Background = Ui.Res<Brush>("Surface3");
        progressDone.Background = Ui.Res<Brush>("Accent");
        progressFailed.Background = Ui.Res<Brush>("Error");
        progress.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { progressDone, progressFailed } };
        progress.SizeChanged += (_, _) => RenderFooter();
        stop = Ui.IconTextButton(Ui.IconStop, "Parar", click: (_, _) => { queue.Stop(); Say("Parei a fila. As que já estavam gerando terminam; o resto ficou aguardando."); });
        stop.ToolTip = "As imagens que estão na fila voltam a aguardar. As que já estão gerando terminam.";
        stop.Margin = new Thickness(0, 0, 10, 0);
        run = Ui.IconTextButton(Ui.IconPlay, "Gerar lote", primary: true, (_, _) => runAction?.Invoke());
        run.Margin = new Thickness(0);
        run.HorizontalAlignment = HorizontalAlignment.Stretch;
        // the summary on one line, the progress under it, then the send button across the card
        // (like "Gerar imagem" in the studio), with "Parar" beside it while the queue has jobs
        var summary = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        sumInfo.Margin = new Thickness(16, 0, 0, 0);
        sumInfo.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(sumInfo, Dock.Right);
        summary.Children.Add(sumInfo);
        summary.Children.Add(sumTitle);
        var buttons = new Grid();
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(run, 1);
        buttons.Children.Add(stop);
        buttons.Children.Add(run);
        var footer = new StackPanel { Margin = new Thickness(0, 16, 0, 0), Children = { summary, progress, runNote, buttons } };

        var queuePanel = Ui.Rows(
            (queueHead, GridLength.Auto), (sheet, new GridLength(1, GridUnitType.Star)),
            (details, GridLength.Auto), (footer, GridLength.Auto));
        sheetRow = queuePanel.RowDefinitions[1];
        detailsRow = queuePanel.RowDefinitions[2];

        // ------------------------------------------------------------ layout
        var body = new Grid { Margin = new Thickness(26, 0, 26, 26) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(440) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        var left = Ui.Card(builder);
        var right = Ui.Card(queuePanel);
        Grid.SetColumn(right, 2);
        body.Children.Add(left);
        body.Children.Add(right);
        var root = new DockPanel { Background = Ui.Res<Brush>("Bg") };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(body);
        Content = root;

        // ------------------------------------------------------------ wiring
        queue.Changed += RenderQueue;
        var builderCatalogRevision = wb.CatalogRevision;
        wb.Changed += () =>
        {
            if (builderCatalogRevision != wb.CatalogRevision)
            {
                builderCatalogRevision = wb.CatalogRevision;
                picks.Clear();
            }
            if (IsVisible) RenderBuilder();
        };
        studio.CurrentChanged += () => { if (IsVisible) RenderBuilder(); };
        studio.SettingsChanged += () => { if (IsVisible) RenderQueue(); };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { ticker.Stop(); return; }
            RenderBuilder();
            RenderQueue();
            ticker.Start();
        };
        ticker.Tick += (_, _) => Tick();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Hide(); };
        Closing += (_, e) =>
        {
            if (closeForGood) return;
            e.Cancel = true; // keep the queue (and a running batch) for when it opens again
            Hide();
        };

        RenderBuilder();
        RenderQueue();
    }

    /// <summary>The app is closing: let the window close for real.</summary>
    public void AllowClose() => closeForGood = true;

    // for the --selftest run: the same paths as the clicks
    internal void PickAndAdd(string axisId, IEnumerable<string> ids)
    {
        axisButtons.First(r => (string)r.Tag == axisId).IsChecked = true;
        SetPicks(ids);
        AddPicked();
    }
    internal void UseEdits(bool on) => (on ? editMode : newMode).IsChecked = true;
    internal void SelectJob(BatchJob job) => Select(job);
    internal string Said => builderSay.Text;
    internal string RunLabel => run.Content is StackPanel { Children: [_, TextBlock t] } ? t.Text : "";

    static TextBlock Legend(string text) => new() { Text = text.ToUpperInvariant(), Style = Ui.Style("Legend"), Margin = new Thickness(0, 18, 0, 8) };

    bool Editing => editMode.IsChecked == true && studio.Current is not null;
    List<string> Picks => picks.TryGetValue(axis, out var p) ? p : picks[axis] = [];

    void Say(string text) => builderSay.Text = text;

    /* ============================================================ builder */

    void RenderBuilder()
    {
        var img = studio.Current;
        var canEdit = img is not null && img.Selection is not null;
        editMode.IsEnabled = canEdit;
        editMode.ToolTip = canEdit ? "Cada variação ajusta a imagem escolhida no estúdio, mudando só o que você marcar" : "Escolha uma imagem no estúdio (gere uma ou clique numa recente) para ajustar a partir dela";
        if (!canEdit && editMode.IsChecked == true) newMode.IsChecked = true;
        var editing = Editing;

        modeHint.Text = editing
            ? "Cada variação ajusta a imagem escolhida e muda só o que você marcar: o rosto, a roupa e o traço ficam. É o jeito de montar um conjunto de expressões da mesma personagem."
            : "Cada variação vira uma imagem nova, com o prompt montado pelos campos da tela. O rosto pode variar um pouco de uma para outra.";

        startPicture.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        if (editing)
        {
            startImage.Source = Png.Load(store.ThumbPath(img!), 120);
            startTitle.Text = "Imagem escolhida no estúdio";
            startInfo.Text = img!.KindName + "  ·  " + img.ShownSize + "  ·  " + (img.NpcCaption ?? img.Id);
            var pending = Variants.PendingChanges(wb, img);
            startNote.Text = pending.Count == 0 ? "" : "Cada ajuste também leva o que já mudou na tela desde esta imagem: " + string.Join(", ", pending.Select(c => c.LabelPt)) + ".";
            startNote.Foreground = Ui.Res<Brush>("Muted");
        }
        else
        {
            var format = wb.Catalog.Vars["format"].Find(Generation.FormatOf(wb.Sel))?.Pt.Split(" (")[0] ?? "Formato livre";
            startTitle.Text = wb.Prefab.Name;
            startInfo.Text = $"{format}  ·  {wb.Result.Used.Count} campos  ·  como está na tela agora";
            startNote.Text = wb.ManualPrompt is null ? ""
                : "O prompt está editado à mão: “Adicionar como está” e Repetir usam o texto editado; as outras variações montam o prompt pelos campos.";
            startNote.Foreground = Ui.Res<Brush>("Accent");
        }
        startNote.Visibility = startNote.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        Ui.SetText(addAsIs, editing ? "Adicionar o ajuste da tela" : "Adicionar como está");
        addAsIs.ToolTip = editing
            ? "Um ajuste com tudo que mudou na tela desde a imagem escolhida (o mesmo pedido do Ajuste rápido)"
            : "Uma imagem exatamente como está na tela, com o prompt como está no painel Prompt";
        RenderOptions();
    }

    void RenderOptions()
    {
        var editing = Editing;
        var why = Variants.Unavailable(wb, axis, editing);
        var list = why is null ? Variants.Options(wb, axis) : [];
        var current = Variants.CurrentId(wb, axis);
        var key = $"{axis}|{why}|{current}|{copies}|{string.Join(",", list.Select(o => o.Id))}";
        if (why is null) Picks.RemoveAll(id => axis != Variants.Repeat && list.All(o => o.Id != id));
        if (key != optionsKey)
        {
            optionsKey = key;
            options.Children.Clear();
            quickPicks.Children.Clear();
            if (why is not null) options.Children.Add(Note(why));
            else if (axis == Variants.Repeat) options.Children.Add(CopiesPicker());
            else
            {
                foreach (var group in list.GroupBy(o => o.Group))
                {
                    if (group.Key is { } name) options.Children.Add(Ui.Text(name, "Label", new Thickness(2, options.Children.Count == 0 ? 0 : 8, 0, 6)));
                    var wrap = new WrapPanel();
                    foreach (var o in group) wrap.Children.Add(Chip(o, o.Id == current));
                    options.Children.Add(wrap);
                }
                if (axis == Variants.Expression)
                {
                    var kit = Variants.NpcKit.Where(id => list.Any(o => o.Id == id)).ToList();
                    quickPicks.Children.Add(Mini("Kit NPC", "Marca " + string.Join(", ", kit.Select(id => list.First(o => o.Id == id).Label.ToLowerInvariant())) + ": expressões que se distinguem bem", () => SetPicks(kit)));
                }
                quickPicks.Children.Add(Mini("Todas", "Marca todas as opções", () => SetPicks(list.Select(o => o.Id))));
                quickPicks.Children.Add(Mini("Nenhuma", "Desmarca tudo", () => SetPicks([])));
            }
        }
        UpdatePicked(why);
    }

    void SetPicks(IEnumerable<string> ids)
    {
        var p = Picks;
        p.Clear();
        p.AddRange(ids);
        optionsKey = "";
        RenderOptions();
    }

    void UpdatePicked(string? why = null)
    {
        why ??= Variants.Unavailable(wb, axis, Editing);
        var n = axis == Variants.Repeat ? copies : Picks.Count;
        pickedText.Text = why is not null || axis == Variants.Repeat ? "" : n switch { 0 => "Nenhuma marcada", 1 => "1 marcada", _ => $"{n} marcadas" };
        Ui.SetText(add, n == 0 || why is not null ? "Adicionar à fila"
            : axis == Variants.Repeat ? $"Adicionar {n} cópias"
            : n == 1 ? "Adicionar 1 variação" : $"Adicionar {n} variações");
        add.IsEnabled = why is null && n > 0;
    }

    ToggleButton Chip(VariantOption o, bool isCurrent)
    {
        var chip = Ui.Chip(isCurrent ? o.Label + "  ·  atual" : o.Label);
        chip.IsChecked = Picks.Contains(o.Id);
        chip.ToolTip = isCurrent ? "É o que está na tela agora" : null;
        chip.Click += (_, _) =>
        {
            var p = Picks;
            if (!p.Remove(o.Id)) p.Add(o.Id);
            UpdatePicked();
        };
        return chip;
    }

    static Button Mini(string text, string tip, Action click)
    {
        var b = Ui.Button(text, click: (_, _) => click());
        b.Style = Ui.Style("Mini");
        b.ToolTip = tip;
        return b;
    }

    static TextBlock Note(string text)
    {
        var t = Ui.Text(text, "Small", new Thickness(2, 4, 0, 0));
        t.Foreground = Ui.Res<Brush>("Subtle");
        return t;
    }

    /// <summary>"Repetir": how many copies, with − and + around the number.</summary>
    UIElement CopiesPicker()
    {
        var number = new TextBlock { Text = copies.ToString(), FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res<Brush>("Ink"), Width = 46, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Button Step(string text, int delta)
        {
            var b = Ui.Button(text, click: (_, _) =>
            {
                copies = Math.Clamp(copies + delta, 2, 8);
                number.Text = copies.ToString();
                UpdatePicked();
            });
            b.Width = 38;
            b.Margin = new Thickness(0);
            return b;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 10), Children = { Step("−", -1), number, Step("+", 1), Ui.Text("cópias", "Label", new Thickness(12, 0, 0, 0)) } };
        return new StackPanel
        {
            Children =
            {
                row,
                Note("O mesmo prompt várias vezes. Cada cópia sai um pouco diferente, e você fica com a melhor.")
            }
        };
    }

    void AddPicked()
    {
        var plan = axis == Variants.Repeat
            ? new VariantPlan(Variants.Copies(wb, copies), 0)
            : Variants.Build(wb, axis, Picks, Editing ? studio.Current : null);
        Enqueue(plan, "Já é assim na imagem escolhida");
        if (plan.Jobs.Count > 0 && axis != Variants.Repeat) SetPicks([]);
    }

    void AddAsIs()
    {
        var plan = Variants.AsIs(wb, Editing ? studio.Current : null);
        if (plan.Jobs.Count == 0) { Say("Nada mudou na tela desde a imagem escolhida: mude algum campo primeiro, ou use Imagens novas."); return; }
        Enqueue(plan, "");
    }

    void Enqueue(VariantPlan plan, string skippedReason)
    {
        if (plan.Jobs.Count > 0)
        {
            queue.Add(plan.Jobs);
            Select(plan.Jobs[0]);
        }
        var added = plan.Jobs.Count switch { 0 => "Nada entrou na fila.", 1 => "1 imagem entrou na fila.", var n => $"{n} imagens entraram na fila." };
        var skipped = plan.Skipped switch { 0 => "", 1 => $" Pulei 1: {skippedReason.ToLowerInvariant()}.", var n => $" Pulei {n}: {skippedReason.ToLowerInvariant()}." };
        Say(added + skipped);
    }

    /* ============================================================== queue */

    void RenderQueue()
    {
        var jobs = queue.Jobs;
        foreach (var gone in tileOf.Keys.Where(j => !jobs.Contains(j)).ToList())
        {
            tiles.Children.Remove(tileOf[gone]);
            tileOf.Remove(gone);
        }
        if (selected is not null && !jobs.Contains(selected)) selected = null;
        for (var i = 0; i < jobs.Count; i++)
        {
            var job = jobs[i];
            if (!tileOf.TryGetValue(job, out var tile))
            {
                tile = new BatchTile(job, store, Select, Open, Retry, queue.Remove);
                tileOf[job] = tile;
            }
            if (tiles.Children.IndexOf(tile) != i)
            {
                tiles.Children.Remove(tile);
                tiles.Children.Insert(i, tile);
            }
            tile.Update(ReferenceEquals(job, selected));
        }
        emptyState.Visibility = jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        details.Visibility = jobs.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        clear.Visibility = jobs.Any(j => j.State != JobState.Running) ? Visibility.Visible : Visibility.Collapsed;
        queueInfo.Text = jobs.Count switch { 0 => "", 1 => "1 imagem", var n => $"{n} imagens" };
        RenderDetails();
        RenderFooter();
    }

    void Select(BatchJob job)
    {
        selected = job;
        foreach (var (j, tile) in tileOf) tile.Update(ReferenceEquals(j, job));
        RenderDetails();
        if (tileOf.TryGetValue(job, out var t)) t.BringIntoView();
    }

    void Retry(BatchJob job)
    {
        if (studio.JobIssue(job, retry: true) is { } issue) { Say(issue); return; }
        queue.Retry(job, studio.Model, studio.Quality);
        Select(job);
    }

    void Open(BatchJob job)
    {
        if (job.Image is { } img) Process.Start(new ProcessStartInfo(img.Path) { UseShellExecute = true });
    }

    void ClearQueue()
    {
        selected = null;
        queue.Clear();
        Say("");
    }

    void RenderDetails()
    {
        var j = selected;
        if (j is null) expanded = false;
        sheet.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        detailsRow.Height = expanded ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        // The sheet gives the prompt its space until the user returns to the tiles.
        sheetRow.Height = expanded ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        detailPrompt.Height = expanded ? double.NaN : 72;
        promptSize.Content = expanded ? "Reduzir" : "Expandir";
        promptSize.ToolTip = expanded ? "Voltar à fila" : "Ler o pedido completo";
        detailHint.Visibility = j is null ? Visibility.Visible : Visibility.Collapsed;
        detailBody.Visibility = j is null ? Visibility.Collapsed : Visibility.Visible;
        if (j is null) return;
        detailTitle.Text = $"{j.Number}.  {j.Label}";
        detailState.Text = BatchTile.StateText(j);
        detailState.Foreground = BatchTile.StateBrush(j);
        var engine = j.Catalog?.Engine ?? wb.Engine;
        detailMeta.Text = $"{j.Kind}  ·  {engine.FindPrefab(j.Selection.PrefabId).Name}  ·  {j.Size.Replace('x', '×')}" + studio.JobCostSuffix(j);
        detailError.Text = j.Error ?? j.UpscaleWarning ?? "";
        detailError.Visibility = detailError.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        // an edit request opens with the same "keep everything else" lines; what it changes comes first here
        var shown = j.IsEdit && !expanded ? string.Join("\n", j.Prompt.Split('\n').Where(l => l.StartsWith("- "))) : j.Prompt;
        detailPromptLabel.Text = j.IsEdit ? (expanded ? "Pedido de ajuste completo" : "Alterações solicitadas") : "Prompt" + (j.HandEdited ? "  ·  editado à mão" : "");
        if (detailPrompt.Text != shown) detailPrompt.Text = shown;
        detailPrompt.ToolTip = j.IsEdit ? j.Prompt : null;

        detailActions.Children.Clear();
        void Offer(string glyph, string text, Action click, bool primary = false) =>
            detailActions.Children.Add(Ui.IconTextButton(glyph, text, primary, (_, _) => click()));
        switch (j.State)
        {
            case JobState.Done:
                Offer(Ui.IconSparkle, "Usar no estúdio", () =>
                {
                    studio.Pick(j.Image!);
                    Say($"A imagem {j.Number} está no estúdio, com os campos de quando foi feita.");
                });
                Offer(Ui.IconOpen, "Abrir", () => Open(j));
                Offer(Ui.IconFolder, "Mostrar na pasta", () => Process.Start("explorer.exe", $"/select,\"{j.Image!.Path}\""));
                break;
            case JobState.Failed:
                Offer(Ui.IconRetry, (queue.Busy ? "Recolocar na fila" : "Tentar de novo") +
                    (studio.JobIssue(j, retry: true) is null ? studio.EstimateSuffix([j]) : ""),
                    () => Retry(j), primary: !queue.Busy);
                Offer(Ui.IconClose, "Tirar da fila", () => queue.Remove(j));
                break;
            case JobState.Waiting or JobState.Queued:
                Offer(Ui.IconClose, "Tirar da fila", () => queue.Remove(j));
                break;
        }
        detailActions.Visibility = detailActions.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void RenderFooter()
    {
        var jobs = queue.Jobs;
        int total = jobs.Count, waiting = queue.Count(JobState.Waiting), queued = queue.Count(JobState.Queued),
            running = queue.Count(JobState.Running), done = queue.Count(JobState.Done), failed = queue.Count(JobState.Failed);
        var fake = studio.Fake;
        var settings = studio.SettingsSummary;
        var spent = queue.Spent > 0 ? $"  ·  gasto {Pricing.Money(queue.Spent, fake)}" : "";

        var failureCount = failed switch { 0 => "", 1 => "  ·  1 falhou", _ => $"  ·  {failed} falharam" };
        if (total == 0)
        {
            sumTitle.Text = "Nada na fila";
            sumInfo.Text = settings;
        }
        else if (queue.Busy)
        {
            sumTitle.Text = $"{done} de {total} prontas" + failureCount + spent;
            sumInfo.Text = $"gerando {running}" + (queued > 0 ? $", {queued} na fila" : "") + $"  ·  {settings}";
        }
        else
        {
            sumTitle.Text = (total == 1 ? "1 imagem" : $"{total} imagens") + (done > 0 ? $"  ·  {done} prontas" : "") + failureCount + spent;
            sumInfo.Text = settings;
        }
        sumTitle.ToolTip = sumTitle.Text;
        sumInfo.ToolTip = $"{settings} · Até {BatchQueue.Parallel} imagens por vez.\nAltere o provedor no painel Geração de imagens da janela principal.";

        var started = done + failed + running;
        progress.Visibility = started > 0 ? Visibility.Visible : Visibility.Collapsed;
        progressDone.Width = total == 0 ? 0 : progress.ActualWidth * done / total;
        progressFailed.Width = total == 0 ? 0 : progress.ActualWidth * failed / total;

        stop.Visibility = queued > 0 ? Visibility.Visible : Visibility.Collapsed;
        run.Style = Ui.Style("Primary");
        runNote.Visibility = Visibility.Collapsed;
        var toSend = jobs.Where(j => j.State == JobState.Waiting).ToList();
        if (toSend.Count > 0)
        {
            var cost = studio.EstimateSuffix(toSend);
            var issue = toSend.Select(j => studio.JobIssue(j)).FirstOrDefault(reason => reason is not null);
            Ui.SetText(run, (toSend.Count == 1 ? "Gerar 1 imagem" : $"Gerar {toSend.Count} imagens") + cost);
            run.IsEnabled = issue is null;
            run.ToolTip = issue ?? $"Envia {toSend.Count} pedido(s) para {settings}.";
            ToolTipService.SetShowOnDisabled(run, true);
            runAction = () =>
            {
                if (!fake && toSend.Count >= 5 && MessageBox.Show(this,
                        $"Gerar {toSend.Count} imagens com {settings}?\n\nCusto estimado{cost}.",
                        "Gerar lote", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                queue.Start(studio.Model, studio.Quality);
                Say("");
            };
        }
        else if (failed > 0)
        {
            var retryable = jobs.Where(j => j.State == JobState.Failed && studio.JobIssue(j, retry: true) is null).ToHashSet();
            var cost = studio.EstimateSuffix(retryable);
            var requeue = queue.Busy && retryable.Count > 0;
            if (requeue) run.Style = Ui.Style("Soft");
            Ui.SetText(run, retryable.Count == 0 ? "Tentar de novo" :
                (requeue ? "Recolocar na fila" : "Tentar de novo") + $" ({retryable.Count})");
            runNote.Text = (requeue
                ? "As novas tentativas vão para o fim da fila. As imagens em andamento continuam."
                : "Só as imagens com falha serão reenviadas.") + cost;
            runNote.Visibility = retryable.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            run.IsEnabled = retryable.Count > 0;
            run.ToolTip = retryable.Count > 0 ? runNote.Text
                : studio.JobIssue(jobs.First(j => j.State == JobState.Failed), retry: true);
            ToolTipService.SetShowOnDisabled(run, true);
            runAction = () => queue.RetryFailed(studio.Model, studio.Quality, retryable.Contains);
        }
        else
        {
            Ui.SetText(run, queue.Busy ? "Gerando…" : total == 0 ? "Gerar lote" : "Tudo pronto");
            run.IsEnabled = false;
            run.ToolTip = null;
            runAction = null;
        }
    }

    void Tick()
    {
        if (!queue.Jobs.Any(j => j.State == JobState.Running)) return;
        foreach (var tile in tileOf.Values) tile.Tick();
        if (selected is { State: JobState.Running } s) detailState.Text = BatchTile.StateText(s);
    }
}
