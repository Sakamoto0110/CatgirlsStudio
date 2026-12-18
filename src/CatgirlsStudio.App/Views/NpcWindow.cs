using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CatgirlsStudio.App.Studio;
using CatgirlsStudio.App.Theme;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.App.Views;

/// <summary>
/// The NPC window. Across the top, the saved NPCs as avatars (and "Nova NPC"). Left, for the
/// chosen one: her profile (name, role, personality, who she is) and the two steps that make
/// her set, a neutral reference portrait and then expressions, outfits and scenes made from it.
/// Right, the set itself: each image is compared side by side with the reference and approved
/// or marked where it drifted. Closing only hides the window, so images being made keep coming in.
/// </summary>
internal sealed class NpcWindow : Window
{
    const string IconPrev = "", IconNext = "";

    readonly Workbench wb;
    readonly StudioPanel studio;
    readonly NpcBook book;
    readonly BatchQueue queue;
    readonly ImageStore store;

    Npc? npc;
    string axis = Variants.Expression;
    string framing = NpcSet.Framings[0].Id;
    // picks per NPC and axis, so switching between them keeps each one's choices
    readonly Dictionary<(string Npc, string Axis), List<string>> picks = [];
    NpcImage? selectedImage;
    BatchJob? selectedJob;
    double spent;
    bool loading, closeForGood;

    // ---- the NPCs (top strip)
    readonly StackPanel strip = new() { Orientation = Orientation.Horizontal };
    readonly Dictionary<string, Avatar> avatarOf = [];

    // ---- profile (left card)
    readonly Grid work = new();
    readonly StackPanel noNpc;
    readonly Border emptyCard;
    readonly Image refImage = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock refEmpty;
    readonly TextBox name = new() { Style = Ui.Style("Input"), Tag = "Nome", FontSize = 16, FontWeight = FontWeights.SemiBold, Padding = new Thickness(10, 5, 10, 6) };
    readonly TextBox role = new() { Style = Ui.Style("Input"), Tag = "Papel na história (ex.: dona da padaria)", Margin = new Thickness(0, 8, 0, 0) };
    readonly TextBox personality = new()
    {
        Style = Ui.Style("Input"), Tag = "Personalidade: como ela é, do que gosta, como fala…", Margin = new Thickness(0, 10, 0, 0),
        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 60, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
    readonly WrapPanel traits = new();
    readonly DispatcherTimer saveSoon = new() { Interval = TimeSpan.FromMilliseconds(600) };

    // ---- step 1: the reference portrait
    readonly TextBlock portraitHint = Ui.Text("", "Small", new Thickness(0, 0, 0, 10));
    readonly List<RadioButton> framingButtons = [];
    readonly Button makePortrait, useStudio;

    // ---- step 2: variants
    readonly List<RadioButton> axisButtons = [];
    readonly TextBlock axisHint = Ui.Text("", "Small", new Thickness(0, 8, 0, 0));
    readonly TextBlock pickedText = Ui.Text("", "Label");
    readonly StackPanel quickPicks = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    readonly StackPanel chips = new();
    readonly Button add;
    readonly TextBlock say = Ui.Text("", "Small", new Thickness(0, 8, 0, 0));
    readonly TextBlock step2 = Legend("2 · Variações a partir dela");
    readonly ScrollViewer leftScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    string chipsKey = "";

    // ---- sending (pinned under the left card)
    readonly TextBlock runInfo = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    readonly Button run, stop;
    Action? runAction;

    // ---- the set (right card)
    readonly TextBlock setInfo = Ui.Text("", "Small", new Thickness(0, 2, 0, 10));
    readonly Button accept;
    readonly WrapPanel tiles = new() { Margin = new Thickness(0, 4, 0, 0) };
    readonly StackPanel setEmpty;
    readonly Dictionary<BatchJob, BatchTile> jobTiles = [];
    readonly Dictionary<NpcImage, NpcTile> imageTiles = [];
    List<NpcImage> shownImages = [];

    // ---- side by side (replaces the grid while an image is being reviewed)
    readonly Grid sheet;
    readonly Grid compare;
    readonly Button review;
    readonly Image cmpRef = new() { Stretch = Stretch.Uniform }, cmpImg = new() { Stretch = Stretch.Uniform };
    readonly TextBlock cmpImgLabel = Ui.Text("", "Small", new Thickness(2, 6, 0, 0));
    readonly TextBlock cmpTitle = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
    readonly TextBlock cmpCount = Ui.Text("", "Small", new Thickness(0, 0, 8, 0));
    readonly TextBlock cmpMeta = Ui.Text("", "Small", new Thickness(0, 8, 0, 10));
    readonly TextBlock cmpCheck = Ui.Text("", "Small", new Thickness(0, 10, 0, 0));
    readonly StackPanel cmpAsk;
    readonly Button prev, next;
    readonly ToggleButton flagFace, flagSilhouette, flagProportions;
    readonly WrapPanel cmpActions = new() { Margin = new Thickness(0, 10, 0, -8) };

    readonly DispatcherTimer ticker = new() { Interval = TimeSpan.FromSeconds(1) };

    public NpcWindow(Window owner, Workbench wb, StudioPanel studio, NpcBook book, BatchQueue queue)
    {
        this.wb = wb;
        this.studio = studio;
        this.book = book;
        this.queue = queue;
        store = studio.Gen.Store;

        Owner = owner;
        Title = "NPCs · Catgirls Studio" + (studio.Fake ? " · modo de teste" : "");
        Width = Math.Min(1340, SystemParameters.WorkArea.Width - 40);
        Height = Math.Min(960, SystemParameters.WorkArea.Height - 40);
        MinWidth = 1040;
        MinHeight = 680;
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
        name.Foreground = Ui.Res<Brush>("Ink");
        cmpTitle.Foreground = Ui.Res<Brush>("Ink");
        runInfo.Foreground = Ui.Res<Brush>("Muted");

        // ------------------------------------------------------------ header and the NPCs
        var subtitle = Ui.Text("Um retrato de referência e, a partir dele, expressões, roupas e cenas com o mesmo rosto. Cada imagem é comparada com a referência antes de entrar no conjunto.", "Small", new Thickness(0, 3, 0, 0));
        subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
        var header = new StackPanel { Margin = new Thickness(26, 18, 26, 12), Children = { Ui.Text("NPCs", "Title"), subtitle } };
        var stripScroll = new ScrollViewer
        {
            Content = strip,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(26, 0, 26, 12)
        };

        // ------------------------------------------------------------ profile
        refEmpty = Ui.Glyph(Ui.IconPerson, 26, "Subtle");
        var refFrame = new Border
        {
            Width = 84,
            Height = 126,
            CornerRadius = new CornerRadius(11),
            Background = Checker(),
            BorderBrush = Ui.Res<Brush>("Line"),
            BorderThickness = new Thickness(1),
            Child = new Grid { Children = { refEmpty, refImage } },
            Clip = new RectangleGeometry(new Rect(0, 0, 84, 126), 11, 11),
            Cursor = Cursors.Hand,
            ToolTip = "O retrato de referência. Clique duas vezes para abrir."
        };
        refFrame.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2 && Reference() is { } r) OpenFile(r.Path); };
        foreach (var box in new[] { name, role, personality }) box.TextChanged += (_, _) => Edited();
        saveSoon.Tick += (_, _) => SaveProfile();

        var who = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Children = { name, role } };
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(who, 2);
        top.Children.Add(refFrame);
        top.Children.Add(who);

        var toStudio = Ui.IconTextButton(Ui.IconOpen, "Abrir no estúdio", click: (_, _) => OpenInStudio(), style: "Mini");
        toStudio.ToolTip = "Leva a NPC para o estúdio, com o retrato dela escolhido e o rosto, o cabelo e o corpo travados";
        var refresh = Ui.IconTextButton(Ui.IconSync, "Atualizar com a tela", click: (_, _) => UpdateFromScreen(), style: "Mini");
        refresh.ToolTip = "Troca quem ela é (e a roupa de sempre) pelo que está na tela do estúdio agora";
        var delete = Ui.Icon(Ui.IconDelete, "Apagar a NPC (as imagens dela continuam na galeria)", (_, _) => DeleteNpc());
        delete.Width = delete.Height = 30;
        foreach (var b in new[] { toStudio, refresh, delete }) b.Margin = new Thickness(0, 0, 6, 6);
        var profileActions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0), Children = { toStudio, refresh, delete } };

        // ------------------------------------------------------------ step 1
        var framingGroup = "framing-" + Guid.NewGuid().ToString("N");
        var framingBar = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (id, label) in NpcSet.Framings)
        {
            var r = new RadioButton { Content = label, Tag = id, GroupName = framingGroup, Style = Ui.Style("Segment"), IsChecked = id == framing };
            r.Checked += (_, _) => { framing = id; RenderBuilder(); };
            framingButtons.Add(r);
            framingBar.Children.Add(r);
        }
        makePortrait = Ui.IconTextButton(Ui.IconPerson, "Gerar retrato neutro", click: (_, _) => MakePortrait(), style: "Soft");
        makePortrait.HorizontalAlignment = HorizontalAlignment.Stretch;
        makePortrait.Margin = new Thickness(0, 10, 0, 0);
        useStudio = Ui.IconTextButton(Ui.IconPicture, "Usar a do estúdio", click: (_, _) => UseStudioImage(), style: "Mini");
        useStudio.Margin = new Thickness(0);
        useStudio.VerticalAlignment = VerticalAlignment.Center;
        var step1Head = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 18, 0, 8) };
        DockPanel.SetDock(useStudio, Dock.Right);
        step1Head.Children.Add(useStudio);
        step1Head.Children.Add(new TextBlock { Text = "1 · RETRATO DE REFERÊNCIA", Style = Ui.Style("Legend"), Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center });

        // ------------------------------------------------------------ step 2
        var axisGroup = "npc-axis-" + Guid.NewGuid().ToString("N");
        var axisBar = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (id, label) in NpcSet.Axes)
        {
            var r = new RadioButton { Content = label, Tag = id, GroupName = axisGroup, Style = Ui.Style("Segment"), IsChecked = id == axis };
            r.Checked += (_, _) => { axis = id; say.Text = ""; RenderBuilder(); };
            axisButtons.Add(r);
            axisBar.Children.Add(r);
        }
        var pickHead = new DockPanel { Margin = new Thickness(0, 12, 0, 8), LastChildFill = false };
        DockPanel.SetDock(quickPicks, Dock.Right);
        pickHead.Children.Add(quickPicks);
        pickHead.Children.Add(pickedText);
        add = Ui.IconTextButton(Ui.IconAdd, "Adicionar à fila", click: (_, _) => AddPicked(), style: "Soft");
        add.HorizontalAlignment = HorizontalAlignment.Stretch;
        add.Margin = new Thickness(0, 8, 0, 0);

        var leftContent = new StackPanel
        {
            Margin = new Thickness(0, 0, 10, 4),
            Children =
            {
                top, personality,
                new TextBlock { Text = "QUEM ELA É", Style = Ui.Style("Legend"), Margin = new Thickness(0, 14, 0, 8) },
                traits, profileActions,
                new Border { Height = 1, Background = Ui.Res<Brush>("Line"), Margin = new Thickness(0, 10, 0, 0) },
                step1Head, portraitHint,
                new Border { Style = Ui.Style("SegmentBar"), Child = framingBar, HorizontalAlignment = HorizontalAlignment.Left },
                makePortrait,
                step2,
                new Border { Style = Ui.Style("SegmentBar"), Child = axisBar, HorizontalAlignment = HorizontalAlignment.Left },
                axisHint, pickHead, chips, add, say
            }
        };

        stop = Ui.IconTextButton(Ui.IconStop, "Parar", click: (_, _) => { queue.Stop(Mine); Say("Parei. As que já estavam gerando terminam; o resto voltou a aguardar."); });
        stop.Margin = new Thickness(0, 0, 10, 0);
        run = Ui.IconTextButton(Ui.IconPlay, "Gerar", primary: true, (_, _) => runAction?.Invoke());
        run.Margin = new Thickness(0);
        run.HorizontalAlignment = HorizontalAlignment.Stretch;
        var runButtons = new Grid();
        runButtons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        runButtons.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(run, 1);
        runButtons.Children.Add(stop);
        runButtons.Children.Add(run);
        var runBox = new StackPanel { Margin = new Thickness(0, 12, 0, 0), Children = { runInfo, runButtons } };
        leftScroll.Content = leftContent;
        var left = Ui.Rows((leftScroll, Star), (runBox, GridLength.Auto));

        // ------------------------------------------------------------ the set
        accept = Ui.IconTextButton(Ui.IconSave, "Aceitar conjunto", click: (_, _) => AcceptSet(openFolder: true), style: "Mini");
        accept.Margin = new Thickness(0);
        accept.VerticalAlignment = VerticalAlignment.Center;
        review = Ui.IconTextButton(Ui.IconFace, "Revisar", click: (_, _) => ReviewNext(), style: "Mini");
        review.Margin = new Thickness(0, 0, 6, 0);
        review.VerticalAlignment = VerticalAlignment.Center;
        review.ToolTip = "Compara com a referência, uma por uma, as imagens que ainda não foram revisadas";
        var setHead = new DockPanel { LastChildFill = false };
        var setButtons = new StackPanel { Orientation = Orientation.Horizontal, Children = { review, accept } };
        DockPanel.SetDock(setButtons, Dock.Right);
        setHead.Children.Add(setButtons);
        setHead.Children.Add(Ui.Text("Conjunto", "H2"));
        var setEmptyTitle = Ui.Text("O conjunto está vazio", "H2", new Thickness(0, 10, 0, 6));
        setEmptyTitle.HorizontalAlignment = HorizontalAlignment.Center;
        var setEmptyText = Ui.Text("Comece pelo retrato de referência, à esquerda. Depois cada expressão, roupa ou cena aparece aqui para você comparar com ele.", "Small");
        setEmptyText.TextAlignment = TextAlignment.Center;
        setEmpty = new StackPanel { MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { Ui.Glyph(Ui.IconFace, 32, "Subtle"), setEmptyTitle, setEmptyText } };
        sheet = new Grid { Children = { new ScrollViewer { Content = tiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, setEmpty } };

        // side by side, big enough to judge a face: the reference, the image, and the review
        var back = Ui.IconTextButton(IconPrev, "Todas", click: (_, _) => { selectedImage = null; selectedJob = null; RenderSet(); }, style: "Mini");
        back.Margin = new Thickness(0);
        back.ToolTip = "Volta para todas as imagens do conjunto";
        prev = Ui.Icon(IconPrev, "Imagem anterior", (_, _) => Step(-1));
        next = Ui.Icon(IconNext, "Próxima imagem", (_, _) => Step(1));
        prev.Width = next.Width = prev.Height = next.Height = 28;
        cmpCount.VerticalAlignment = VerticalAlignment.Center;
        var arrows = new StackPanel { Orientation = Orientation.Horizontal, Children = { cmpCount, prev, next } };
        var cmpHead = new DockPanel();
        DockPanel.SetDock(back, Dock.Left);
        DockPanel.SetDock(arrows, Dock.Right);
        cmpHead.Children.Add(back);
        cmpHead.Children.Add(arrows);
        cmpHead.Children.Add(cmpTitle);

        var cmpRefLabel = Ui.Text("Referência", "Small", new Thickness(2, 6, 0, 0));
        cmpImgLabel.TextTrimming = TextTrimming.CharacterEllipsis;
        var pictures = new Grid();
        pictures.ColumnDefinitions.Add(new ColumnDefinition());
        pictures.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        pictures.ColumnDefinitions.Add(new ColumnDefinition());
        var refSide = Ui.Rows((Frame(cmpRef), Star), (cmpRefLabel, GridLength.Auto));
        var imgSide = Ui.Rows((Frame(cmpImg), Star), (cmpImgLabel, GridLength.Auto));
        Grid.SetColumn(imgSide, 2);
        pictures.Children.Add(refSide);
        pictures.Children.Add(imgSide);

        flagFace = Flag("Rosto", Drift.Face, "O rosto não parece o mesmo: olhos, formato, traços");
        flagSilhouette = Flag("Silhueta", Drift.Silhouette, "O contorno do corpo, do cabelo ou da roupa mudou sem ter sido pedido");
        flagProportions = Flag("Proporções", Drift.Proportions, "Altura, cabeça ou corpo em outra proporção");
        var askLabel = Ui.Text("Mudou em relação à referência?", "Label", new Thickness(0, 0, 12, 6));
        askLabel.VerticalAlignment = VerticalAlignment.Center;
        cmpAsk = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { askLabel, flagFace, flagSilhouette, flagProportions } };
        compare = Ui.Rows((cmpHead, GridLength.Auto), (cmpMeta, GridLength.Auto), (pictures, Star), (cmpCheck, GridLength.Auto), (cmpAsk, GridLength.Auto), (cmpActions, GridLength.Auto));
        compare.Visibility = Visibility.Collapsed;
        var set = Ui.Rows((setHead, GridLength.Auto), (setInfo, GridLength.Auto), (new Grid { Children = { sheet, compare } }, Star));

        // ------------------------------------------------------------ layout
        work.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(392) });
        work.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        work.ColumnDefinitions.Add(new ColumnDefinition());
        var leftCard = Ui.Card(left);
        var rightCard = Ui.Card(set);
        Grid.SetColumn(rightCard, 2);
        work.Children.Add(leftCard);
        work.Children.Add(rightCard);

        var create = Ui.IconTextButton(Ui.IconAdd, "Nova NPC com a personagem da tela", primary: true, (_, _) => CreateFromScreen());
        create.HorizontalAlignment = HorizontalAlignment.Center;
        create.Margin = new Thickness(0, 16, 0, 0);
        var noNpcTitle = Ui.Text("Nenhuma NPC ainda", "H2", new Thickness(0, 12, 0, 6));
        noNpcTitle.HorizontalAlignment = HorizontalAlignment.Center;
        var noNpcText = Ui.Text("Uma NPC guarda quem a personagem é (espécie, rosto, cabelo e corpo), a personalidade e um retrato de referência. Daí saem expressões, roupas e cenas que continuam sendo ela. Monte a personagem no estúdio e comece por aqui.", "Small");
        noNpcText.TextAlignment = TextAlignment.Center;
        noNpc = new StackPanel { MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { Ui.Glyph(Ui.IconPeople, 40, "Subtle"), noNpcTitle, noNpcText, create } };
        emptyCard = Ui.Card(noNpc);
        var body = new Grid { Margin = new Thickness(26, 0, 26, 26), Children = { work, emptyCard } };

        var root = new DockPanel { Background = Ui.Res<Brush>("Bg") };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(stripScroll, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(stripScroll);
        root.Children.Add(body);
        Content = root;

        // ------------------------------------------------------------ wiring
        book.Changed += () => { if (IsVisible) RenderStrip(); };
        queue.Changed += () => { if (IsVisible) { RenderSet(); RenderRun(); RenderStrip(); } };
        queue.Finished += Finished;
        wb.Changed += () => { if (IsVisible) RenderBuilder(); };
        studio.CurrentChanged += () => { if (IsVisible) RenderBuilder(); };
        studio.SettingsChanged += () => { if (IsVisible) { RenderBuilder(); RenderRun(); RenderCompare(); } };
        ticker.Tick += (_, _) => { foreach (var t in jobTiles.Values) t.Tick(); if (selectedJob is { State: JobState.Running }) RenderCompare(); };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { SaveProfile(); ticker.Stop(); return; }
            RenderAll();
            ticker.Start();
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Hide(); };
        Closing += (_, e) =>
        {
            SaveProfile();
            if (closeForGood) return;
            e.Cancel = true; // keep what is being made for when it opens again
            Hide();
        };

        if (book.All.Count > 0) Open(book.All[0]);
        RenderAll();
    }

    static GridLength Star => new(1, GridUnitType.Star);

    /// <summary>The app is closing: let the window close for real.</summary>
    public void AllowClose() => closeForGood = true;

    // ---- for the --selftest run: the same paths as the clicks
    internal Npc? Current => npc;
    internal void SelectNpc(Npc n) => Open(n);
    internal void SetProfile(string newName, string newRole, string newPersonality)
    {
        name.Text = newName;
        role.Text = newRole;
        personality.Text = newPersonality;
        SaveProfile();
    }
    internal void UseFraming(string id) => framingButtons.First(r => (string)r.Tag == id).IsChecked = true;
    internal void PickAndAdd(string axisId, IEnumerable<string> ids)
    {
        axisButtons.First(r => (string)r.Tag == axisId).IsChecked = true;
        SetPicks(ids);
        AddPicked();
    }
    internal void ShowAxis(string axisId) => axisButtons.First(r => (string)r.Tag == axisId).IsChecked = true;
    internal void Generate() => runAction?.Invoke();
    internal void ReviewImage(NpcImage img) => Select(img);
    internal void ToggleFlag(Drift d) => SetFlag(d, !(selectedImage?.Flags.HasFlag(d) ?? false));
    internal void Approve() => SetReview(Core.Review.Approved);
    internal string Said => say.Text;
    internal string RunLabel => run.Content is StackPanel { Children: [_, TextBlock t] } ? t.Text : "";
    internal string SetLine => setInfo.Text;
    internal bool CanAccept => accept.IsEnabled;
    internal string? AcceptSetForTest() => AcceptSet(openFolder: false);
    internal IReadOnlyList<string> Traits => traits.Children.OfType<Border>().Select(b => ((TextBlock)b.Child).Text).ToList();

    bool Mine(BatchJob j) => npc is not null && j.Npc?.Id == npc.Id;

    void Say(string text) => say.Text = text;

    static TextBlock Legend(string text) =>
        new() { Text = text.ToUpperInvariant(), Style = Ui.Style("Legend"), Margin = new Thickness(0, 18, 0, 8) };

    StoredImage? Reference() => npc?.ReferenceId is { } id ? store.Get(id) : null;

    void RenderAll()
    {
        RenderStrip();
        RenderProfile();
        RenderBuilder();
        RenderSet();
        RenderRun();
    }

    /* ============================================================= the NPCs */

    void RenderStrip()
    {
        var all = book.All;
        foreach (var gone in avatarOf.Keys.Where(id => all.All(n => n.Id != id)).ToList())
        {
            strip.Children.Remove(avatarOf[gone]);
            avatarOf.Remove(gone);
        }
        if (strip.Children.Count == 0 || strip.Children[0] is not NewAvatar)
            strip.Children.Insert(0, new NewAvatar(CreateFromScreen));
        for (var i = 0; i < all.Count; i++)
        {
            var n = all[i];
            if (!avatarOf.TryGetValue(n.Id, out var a)) avatarOf[n.Id] = a = new Avatar(Open);
            a.Show(n, store, ReferenceEquals(n, npc), queue.Jobs.Count(j => j.Npc?.Id == n.Id && j.State is JobState.Queued or JobState.Running));
            if (strip.Children.IndexOf(a) != i + 1)
            {
                strip.Children.Remove(a);
                strip.Children.Insert(i + 1, a);
            }
        }
        work.Visibility = npc is null ? Visibility.Collapsed : Visibility.Visible;
        emptyCard.Visibility = npc is null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>"3 aprovadas · 1 divergiu · 2 a revisar".</summary>
    internal static string Tally(Npc n, string sep)
    {
        int approved = n.Count(Core.Review.Approved), drifted = n.Count(Core.Review.Drifted), pending = n.Count(Core.Review.Pending);
        var parts = new List<string> { approved == 1 ? "1 aprovada" : $"{approved} aprovadas" };
        if (drifted > 0) parts.Add(drifted == 1 ? "1 divergiu" : $"{drifted} divergiram");
        if (pending > 0) parts.Add($"{pending} a revisar");
        return string.Join(sep, parts);
    }

    void Open(Npc n)
    {
        SaveProfile();
        npc = n;
        selectedImage = null;
        selectedJob = null;
        chipsKey = "";
        say.Text = "";
        // the first time: the expressions that read clearly apart, minus the ones she has
        if (!picks.ContainsKey((n.Id, Variants.Expression)))
            picks[(n.Id, Variants.Expression)] = Variants.NpcKit.Where(id => n.Images.All(i => i.Axis != Variants.Expression || i.OptionId != id)).ToList();
        RenderAll();
        if (n.ReferenceId is null) leftScroll.ScrollToTop();
        else ShowVariants();
    }

    /// <summary>Scrolls the left card to step 2, once there is a reference to vary.</summary>
    void ShowVariants() => Dispatcher.BeginInvoke(() =>
    {
        if (step2.IsVisible && leftScroll.Content is UIElement content)
            leftScroll.ScrollToVerticalOffset(Math.Max(0, step2.TranslatePoint(new Point(0, 0), content).Y - 6));
    }, DispatcherPriority.Loaded);

    internal void CreateFromScreen()
    {
        var count = book.All.Count + 1;
        var created = book.Create(count == 1 ? "Nova NPC" : $"Nova NPC {count}", wb.Sel);
        Open(created);
        Say("Guardei quem ela é como está na tela. Dê um nome e comece pelo retrato de referência.");
        Dispatcher.BeginInvoke(() => { name.Focus(); name.SelectAll(); }, DispatcherPriority.Input);
    }

    /* =========================================================== profile */

    void RenderProfile()
    {
        if (npc is null) return;
        loading = true;
        if (name.Text != npc.Name) name.Text = npc.Name;
        if (role.Text != npc.Role) role.Text = npc.Role;
        if (personality.Text != npc.Personality) personality.Text = npc.Personality;
        loading = false;
        var r = Reference();
        refImage.Source = r is null ? null : Png.Load(store.ThumbPath(r), 200);
        refEmpty.Visibility = r is null ? Visibility.Visible : Visibility.Collapsed;
        traits.Children.Clear();
        foreach (var (label, value) in Character.Describe(wb.Engine, npc.Look))
            traits.Children.Add(Pill(value, label));
    }

    static Border Pill(string text, string tip) => new()
    {
        Background = Ui.Res<Brush>("Surface3"),
        CornerRadius = new CornerRadius(9),
        Padding = new Thickness(9, 3, 9, 4),
        Margin = new Thickness(0, 0, 6, 6),
        ToolTip = tip,
        Child = new TextBlock { Text = text, FontSize = 12, Foreground = Ui.Res<Brush>("Ink") }
    };

    void Edited()
    {
        if (loading || npc is null) return;
        npc.Name = name.Text.Trim();
        npc.Role = role.Text.Trim();
        npc.Personality = personality.Text.Trim();
        saveSoon.Stop();
        saveSoon.Start();
    }

    void SaveProfile()
    {
        if (!saveSoon.IsEnabled || npc is null) return;
        saveSoon.Stop();
        book.Touch(npc);
    }

    internal void OpenInStudio()
    {
        if (npc is null) return;
        if (Reference() is { } r) studio.Pick(r);
        else wb.LoadSelection(npc.Look);
        wb.Lock(StudioNpcBridge.For(wb.Catalog).IdentityLocks());
        Say($"{Called()} está no estúdio" + (Reference() is null ? "" : ", com o retrato dela escolhido") + ". O rosto, o cabelo e o corpo ficaram travados.");
        Owner?.Activate();
    }

    void UpdateFromScreen()
    {
        if (npc is null) return;
        var changes = Character.IdentityChanges(wb.Catalog, npc.Look, wb.Sel);
        if (npc.Images.Count > 0 && changes.Count > 0 && MessageBox.Show(this,
                $"Trocar quem {Called()} é pelo que está na tela? Muda: {string.Join(", ", changes.Select(c => c.Label.ToLowerInvariant()))}.\n\nAs imagens que ela já tem continuam no conjunto. As próximas variações partem do retrato de referência, então gere um retrato novo para elas seguirem o visual novo.",
                "Atualizar com a tela", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        npc.Look = wb.Sel.Clone();
        book.Touch(npc);
        RenderProfile();
        Say(changes.Count == 0 ? "Atualizei a roupa e o cenário de sempre dela; quem ela é continua igual." : "Atualizei quem ela é com o que está na tela.");
    }

    void DeleteNpc()
    {
        if (npc is null) return;
        if (MessageBox.Show(this, $"Apagar {Called()}? As imagens dela continuam na galeria e na pasta.", "Apagar NPC", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        var gone = npc;
        saveSoon.Stop();
        npc = null;
        // her images not sent yet go too; the ones generating finish and land in the gallery
        foreach (var j in queue.Jobs.Where(j => j.Npc?.Id == gone.Id && j.State != JobState.Running).ToList()) queue.Remove(j);
        book.Delete(gone);
        if (book.All.Count > 0) Open(book.All[0]);
        else RenderAll();
    }

    string Called() => npc?.Name is { Length: > 0 } n ? n : "A NPC";

    /* ============================================================ builder */

    void RenderBuilder()
    {
        if (npc is null) return;
        var r = Reference();
        var portraitCost = Pricing.Estimate(studio.Quality, Pricing.Sizes["portrait"], 1);
        var background = "fundo transparente";
        portraitHint.Text = r is null
            ? $"A base do conjunto: de frente, com o rosto calmo, sobre {background} e com a roupa de sempre dela."
            : "As variações partem deste retrato. Para trocar, gere outro ou use “Usar como referência” numa imagem do conjunto.";
        var portraitAction = r is null ? "Gerar retrato neutro" : "Gerar outro retrato";
        Ui.SetText(makePortrait, portraitAction + studio.EstimateSuffix(portraitCost));
        makePortrait.IsEnabled = studio.ProviderIssue is null;
        makePortrait.ToolTip = studio.ProviderIssue ?? $"Gerar com {studio.SettingsSummary}, sobre {background}.";
        ToolTipService.SetShowOnDisabled(makePortrait, true);
        var current = studio.Current;
        useStudio.IsEnabled = current is not null && current.Id != npc.ReferenceId;
        useStudio.ToolTip = current is null ? "Escolha uma imagem no estúdio primeiro" : "A imagem escolhida no estúdio vira o retrato de referência dela";

        var setup = r is null ? null : NpcSet.ReferenceSetup(wb, r);
        var why = r is null ? "Primeiro o retrato de referência: as variações partem dele, para o rosto ficar igual."
            : setup is null ? "O retrato de referência não guardou os campos dele. Gere um retrato pelo passo 1." : null;
        axisHint.Text = axis switch
        {
            Variants.Expression => "Ajusta o retrato mudando só a expressão: o rosto, a roupa e o traço ficam.",
            Variants.Outfit => "Ajusta o retrato trocando só a roupa, na mesma pose.",
            _ => "Uma imagem nova, com o retrato anexado como referência de quem ela é: pose, enquadramento e fundo novos."
        };
        var options = setup is null ? [] : NpcSet.Options(wb, setup, axis);
        var currentId = setup is null || axis == Variants.Pose ? null : NpcSet.CurrentId(wb, setup, axis);
        var key = $"{npc.Id}|{axis}|{why}|{currentId}|{string.Join(",", options.Select(o => o.Id))}";
        var mine = Picks;
        if (why is null) mine.RemoveAll(id => options.All(o => o.Id != id) || id == currentId);
        if (key != chipsKey)
        {
            chipsKey = key;
            chips.Children.Clear();
            quickPicks.Children.Clear();
            if (why is not null) chips.Children.Add(Note(why));
            else
            {
                foreach (var group in options.GroupBy(o => o.Group))
                {
                    if (group.Key is { } g) chips.Children.Add(Ui.Text(g, "Label", new Thickness(2, chips.Children.Count == 0 ? 0 : 8, 0, 6)));
                    var wrap = new WrapPanel();
                    foreach (var o in group) wrap.Children.Add(Chip(o, o.Id == currentId));
                    chips.Children.Add(wrap);
                }
                if (axis == Variants.Expression)
                {
                    var kit = Variants.NpcKit.Where(id => options.Any(o => o.Id == id) && id != currentId).ToList();
                    quickPicks.Children.Add(Mini("Kit NPC", "Marca " + string.Join(", ", kit.Select(id => options.First(o => o.Id == id).Label.ToLowerInvariant())) + ": expressões que se distinguem bem", () => SetPicks(kit)));
                }
                quickPicks.Children.Add(Mini("Nenhuma", "Desmarca tudo", () => SetPicks([])));
            }
        }
        var n = why is null ? mine.Count : 0;
        pickedText.Text = why is not null ? "" : n switch { 0 => "Nenhuma marcada", 1 => "1 marcada", _ => $"{n} marcadas" };
        Ui.SetText(add, n == 0 ? "Adicionar à fila" : n == 1 ? "Adicionar 1 variação" : $"Adicionar {n} variações");
        add.IsEnabled = why is null && n > 0;
    }

    List<string> Picks => npc is null ? [] : picks.TryGetValue((npc.Id, axis), out var p) ? p : picks[(npc.Id, axis)] = [];

    void SetPicks(IEnumerable<string> ids)
    {
        var p = Picks;
        p.Clear();
        p.AddRange(ids);
        chipsKey = "";
        RenderBuilder();
    }

    ToggleButton Chip(VariantOption o, bool isCurrent)
    {
        var chip = Ui.Chip(isCurrent ? o.Label + "  ·  no retrato" : o.Label);
        chip.IsChecked = !isCurrent && Picks.Contains(o.Id);
        chip.IsEnabled = !isCurrent;
        chip.ToolTip = isCurrent ? "O retrato de referência já é assim" : null;
        chip.Click += (_, _) =>
        {
            var p = Picks;
            if (!p.Remove(o.Id)) p.Add(o.Id);
            RenderBuilder();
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

    internal void MakePortrait()
    {
        if (npc is null) return;
        var job = NpcSet.PortraitJob(wb, npc, framing, opaque: false);
        if (studio.JobIssue(job) is { } issue) { Say(issue); return; }
        queue.Add([job]);
        queue.Start(studio.Model, studio.Quality, j => ReferenceEquals(j, job));
        Say(npc.ReferenceId is null ? "Gerando o retrato neutro. Ele vira a referência assim que ficar pronto." : "Gerando outro retrato. Se gostar mais dele, use “Usar como referência”.");
        RenderSet();
    }

    void UseStudioImage()
    {
        if (npc is null || studio.Current is not { } img) return;
        var known = npc.Images.FirstOrDefault(i => i.ImageId == img.Id);
        if (known is null)
        {
            known = new NpcImage { ImageId = img.Id, Axis = NpcSet.Portrait, OptionId = "studio", Label = "Retrato do estúdio", Method = NpcImage.New };
            npc.Images.Add(known);
        }
        MakeReference(known);
        Say("A imagem do estúdio virou o retrato de referência dela.");
    }

    void MakeReference(NpcImage img)
    {
        if (npc is null) return;
        npc.ReferenceId = img.ImageId;
        img.Review = Core.Review.Approved;
        img.Flags = Drift.None;
        chipsKey = "";
        book.Touch(npc);
        RenderAll();
    }

    void AddPicked()
    {
        if (npc is null || Reference() is not { } r) return;
        var plan = NpcSet.Plan(wb, npc, r, axis, Picks);
        if (plan.Jobs.Count > 0)
        {
            queue.Add(plan.Jobs);
            // back to the whole set, where the new ones wait with their state
            selectedJob = null;
            selectedImage = null;
            SetPicks([]);
        }
        var added = plan.Jobs.Count switch { 0 => "Nada entrou na fila.", 1 => "1 imagem entrou na fila.", var c => $"{c} imagens entraram na fila." };
        Say(added + (plan.Skipped > 0 ? $" Pulei {plan.Skipped}: o retrato já é assim." : "") + (plan.Jobs.Count > 0 ? " Clique em Gerar para iniciar." : ""));
        RenderSet();
        RenderRun();
    }

    /* ================================================================ run */

    void RenderRun()
    {
        if (npc is null) return;
        var jobs = queue.Jobs.Where(Mine).ToList();
        var waiting = jobs.Where(j => j.State == JobState.Waiting).ToList();
        var failed = jobs.Where(j => j.State == JobState.Failed).ToList();
        int running = jobs.Count(j => j.State == JobState.Running), queued = jobs.Count(j => j.State == JobState.Queued);
        var fake = studio.Fake;
        var settings = studio.SettingsSummary;
        var spentText = spent > 0 ? $"  ·  gasto {Pricing.Money(spent, fake)}" : "";
        stop.Visibility = queued > 0 ? Visibility.Visible : Visibility.Collapsed;
        run.ToolTip = null;
        ToolTipService.SetShowOnDisabled(run, true);
        if (running + queued > 0)
        {
            runInfo.Text = $"Gerando {running}" + (queued > 0 ? $", {queued} na fila" : "") + (waiting.Count > 0 ? $", {waiting.Count} aguardando" : "") + spentText;
            Ui.SetText(run, "Gerando…");
            run.IsEnabled = false;
            runAction = null;
        }
        else if (waiting.Count > 0)
        {
            var cost = studio.EstimateSuffix(waiting);
            var issue = waiting.Select(j => studio.JobIssue(j)).FirstOrDefault(reason => reason is not null);
            runInfo.Text = (waiting.Count == 1 ? "1 imagem na fila" : $"{waiting.Count} imagens na fila") + spentText + "  ·  " + settings;
            if (cost.Length > 0) runInfo.Text += "\nEstimativa" + cost;
            Ui.SetText(run, waiting.Count == 1 ? "Gerar 1 imagem" : $"Gerar {waiting.Count} imagens");
            run.IsEnabled = issue is null;
            run.ToolTip = issue ?? $"Envia {waiting.Count} pedido(s) para {settings}.";
            runAction = () =>
            {
                if (!fake && waiting.Count >= 5 && MessageBox.Show(this, $"Gerar {waiting.Count} imagens de {Called()} com {settings}?\n\nCusto estimado{cost}.",
                        "Gerar o conjunto", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                queue.Start(studio.Model, studio.Quality, Mine);
                Say("");
            };
        }
        else if (failed.Count > 0)
        {
            var retryable = failed.Where(j => studio.JobIssue(j, retry: true) is null).ToHashSet();
            var cost = studio.EstimateSuffix(retryable);
            runInfo.Text = (failed.Count == 1 ? "1 falhou" : $"{failed.Count} falharam") + spentText + "  ·  " + settings;
            if (cost.Length > 0) runInfo.Text += "\nEstimativa para repetir" + cost;
            Ui.SetText(run, retryable.Count > 0 ? $"Tentar de novo ({retryable.Count})" : "Tentar de novo");
            run.IsEnabled = retryable.Count > 0;
            run.ToolTip = retryable.Count > 0 ? "Repete as falhas compatíveis com o provedor selecionado."
                : studio.JobIssue(failed[0], retry: true);
            runAction = () => queue.RetryFailed(studio.Model, studio.Quality, retryable.Contains);
        }
        else
        {
            runInfo.Text = "Nada na fila" + spentText + "  ·  " + settings;
            Ui.SetText(run, "Gerar");
            run.IsEnabled = false;
            runAction = null;
        }
    }

    void Finished(BatchJob job)
    {
        if (job.Npc is not { } tag || book.Find(tag.Id) is not { } owner || job.Image is not { } image) return;
        spent += job.Cost ?? 0;
        var rec = NpcSet.Record(job);
        var firstReference = job.Axis == NpcSet.Portrait && owner.ReferenceId is null;
        if (firstReference)
        {
            owner.ReferenceId = image.Id;
            rec.Review = Core.Review.Approved; // the first portrait is who she is
        }
        else if (job.Source is { } reference) NpcSet.Check(rec, reference, image);
        owner.Images.Add(rec);
        book.Touch(owner);
        // its image is in the set now, so the job leaves the queue
        queue.Remove(job);
        if (ReferenceEquals(selectedJob, job))
        {
            selectedJob = null;
            selectedImage = rec;
        }
        if (ReferenceEquals(owner, npc)) chipsKey = "";
        if (IsVisible) RenderAll();
        // the reference is in: on to the variants
        if (firstReference && ReferenceEquals(owner, npc))
        {
            Say("O retrato ficou pronto e virou a referência. Agora escolha as variações.");
            ShowVariants();
        }
    }

    /* ================================================================ set */

    void RenderSet()
    {
        if (npc is null) return;
        var jobs = queue.Jobs.Where(Mine).ToList();
        shownImages = npc.Images.OrderBy(i => i.ImageId == npc.ReferenceId ? 0 : 1).ThenBy(i => i.At).ToList();
        var order = new List<FrameworkElement>();
        foreach (var gone in jobTiles.Keys.Where(j => !jobs.Contains(j)).ToList()) { tiles.Children.Remove(jobTiles[gone]); jobTiles.Remove(gone); }
        foreach (var gone in imageTiles.Keys.Where(i => !shownImages.Contains(i)).ToList()) { tiles.Children.Remove(imageTiles[gone]); imageTiles.Remove(gone); }
        foreach (var img in shownImages)
        {
            if (!imageTiles.TryGetValue(img, out var tile)) imageTiles[img] = tile = new NpcTile(img, store, Select, i => { if (store.Get(i.ImageId) is { } s) OpenFile(s.Path); });
            tile.Update(ReferenceEquals(img, selectedImage), img.ImageId == npc.ReferenceId);
            order.Add(tile);
        }
        foreach (var job in jobs)
        {
            if (!jobTiles.TryGetValue(job, out var tile)) jobTiles[job] = tile = new BatchTile(job, store, SelectJob, _ => { }, RetryJob, j => queue.Remove(j));
            tile.Update(ReferenceEquals(job, selectedJob));
            order.Add(tile);
        }
        for (var i = 0; i < order.Count; i++)
            if (tiles.Children.IndexOf(order[i]) != i)
            {
                tiles.Children.Remove(order[i]);
                tiles.Children.Insert(i, order[i]);
            }
        while (tiles.Children.Count > order.Count) tiles.Children.RemoveAt(tiles.Children.Count - 1);
        setEmpty.Visibility = order.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        int approved = npc.Count(Core.Review.Approved), pending = npc.Count(Core.Review.Pending);
        Ui.SetText(review, pending > 0 ? $"Revisar ({pending})" : "Revisar");
        review.Visibility = pending > 0 && selectedImage?.Review != Core.Review.Pending ? Visibility.Visible : Visibility.Collapsed;
        setInfo.Text = npc.Images.Count == 0 ? "Nada ainda" : (npc.Images.Count == 1 ? "1 imagem" : $"{npc.Images.Count} imagens") + "  ·  " + Tally(npc, "  ·  ");
        accept.IsEnabled = approved > 0 && pending == 0 && !jobs.Any(j => j.State is JobState.Queued or JobState.Running);
        accept.ToolTip = pending > 0 ? $"Revise {(pending == 1 ? "a que falta" : $"as {pending} que faltam")}: aprove ou marque o que mudou."
            : approved == 0 ? "Aprove pelo menos uma imagem."
            : $"Copia {(approved == 1 ? "a aprovada" : $"as {approved} aprovadas")} para a pasta npcs\\{NpcSet.Slug(Called())} junto das imagens, com um npc.json. As que divergiram ficam de fora.";
        Ui.SetText(accept, npc.Accepted is { } when && npc.Images.All(i => i.At <= when) ? "Conjunto aceito  ·  salvar de novo" : "Aceitar conjunto");
        RenderCompare();
    }

    void Select(NpcImage img)
    {
        selectedImage = img;
        selectedJob = null;
        RenderSet();
    }

    void SelectJob(BatchJob job)
    {
        selectedJob = job;
        selectedImage = null;
        RenderSet();
    }

    /// <summary>The first image still waiting for review, side by side with the reference.</summary>
    void ReviewNext()
    {
        if (shownImages.FirstOrDefault(i => i.Review == Core.Review.Pending) is { } img) Select(img);
    }

    /// <summary>The previous or next image of the set, for reviewing one after another.</summary>
    void Step(int delta)
    {
        if (shownImages.Count == 0) return;
        var at = selectedImage is null ? -1 : shownImages.IndexOf(selectedImage);
        Select(shownImages[((at < 0 ? 0 : at + delta) % shownImages.Count + shownImages.Count) % shownImages.Count]);
    }

    void RetryJob(BatchJob job)
    {
        if (studio.JobIssue(job, retry: true) is { } issue) { Say(issue); return; }
        queue.Retry(job, studio.Model, studio.Quality);
        SelectJob(job);
    }

    ToggleButton Flag(string text, Drift drift, string tip)
    {
        var chip = Ui.Chip(text);
        chip.ToolTip = tip;
        chip.Click += (_, _) => SetFlag(drift, chip.IsChecked == true);
        return chip;
    }

    void SetFlag(Drift drift, bool on)
    {
        if (npc is null || selectedImage is not { } img) return;
        img.Flags = on ? img.Flags | drift : img.Flags & ~drift;
        img.Review = img.Flags != Drift.None ? Core.Review.Drifted : Core.Review.Pending;
        book.Touch(npc);
        RenderSet();
    }

    void SetReview(Review review)
    {
        if (npc is null || selectedImage is not { } img) return;
        img.Review = review;
        if (review == Core.Review.Approved) img.Flags = Drift.None;
        book.Touch(npc);
        // on to the next one waiting for review
        if (review == Core.Review.Approved && shownImages.FirstOrDefault(i => i.Review == Core.Review.Pending) is { } following) selectedImage = following;
        RenderSet();
    }

    void RenderCompare()
    {
        var comparing = npc is not null && (selectedImage is not null || selectedJob is not null);
        compare.Visibility = comparing ? Visibility.Visible : Visibility.Collapsed;
        sheet.Visibility = comparing ? Visibility.Collapsed : Visibility.Visible;
        if (!comparing) return;
        var r = Reference();
        cmpRef.Source = r is null ? null : Png.Load(r.Path, 900);
        cmpActions.Children.Clear();
        prev.Visibility = next.Visibility = selectedImage is not null && shownImages.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        void Offer(string glyph, string text, Action click, bool primary = false, string? tip = null)
        {
            var b = Ui.IconTextButton(glyph, text, primary, (_, _) => click(), primary ? null : "Mini");
            b.Margin = new Thickness(0, 0, 8, 8);
            b.VerticalAlignment = VerticalAlignment.Center;
            b.ToolTip = tip;
            cmpActions.Children.Add(b);
        }

        if (selectedJob is { } job)
        {
            cmpImg.Source = job.Image is { } done ? Png.Load(done.Path, 900) : null;
            cmpImgLabel.Text = job.Label;
            cmpTitle.Text = job.Label;
            cmpCount.Text = "";
            cmpMeta.Text = $"{job.Kind}  ·  {BatchTile.StateText(job)}" + studio.JobCostSuffix(job);
            cmpCheck.Text = job.Error ?? job.UpscaleWarning ?? (job.State == JobState.Waiting ? "Na fila: clique em Gerar, embaixo à esquerda, para mandar." : "Assim que ficar pronta, ela entra no conjunto para você comparar com a referência.");
            cmpCheck.Foreground = Ui.Res<Brush>(job.Error is null && job.UpscaleWarning is null ? "Muted" : "Error");
            cmpAsk.Visibility = Visibility.Collapsed;
            if (job.State == JobState.Failed)
                Offer(Ui.IconRetry, "Tentar de novo" + (studio.JobIssue(job, retry: true) is null ? studio.EstimateSuffix([job]) : ""),
                    () => RetryJob(job), primary: true);
            if (job.State is JobState.Waiting or JobState.Failed) Offer(Ui.IconClose, "Tirar da fila", () => { queue.Remove(job); selectedJob = null; RenderSet(); });
            cmpActions.Visibility = cmpActions.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        var img = selectedImage!;
        var stored = store.Get(img.ImageId);
        var isRef = img.ImageId == npc!.ReferenceId;
        cmpImg.Source = stored is null ? null : Png.Load(stored.Path, 900);
        cmpImgLabel.Text = isRef ? "É a referência" : img.Label;
        cmpTitle.Text = $"{NpcSet.AxisName(img.Axis)}: {img.Label}";
        cmpCount.Text = $"{shownImages.IndexOf(img) + 1} de {shownImages.Count}";
        cmpMeta.Text = NpcSet.MethodName(img.Method) + "  ·  " + (isRef ? "referência" : img.Review switch
        {
            Core.Review.Approved => "aprovada",
            Core.Review.Drifted => "divergiu",
            _ => "a revisar"
        }) + (stored is null ? "  ·  o arquivo sumiu da pasta" : "");
        cmpCheck.Text = isRef ? "Esta é a referência: as outras imagens são comparadas com ela."
            : img.Overlap is { } o ? img.Suggested is { } s && s != Drift.None
                ? $"O app comparou o contorno com a referência ({o:P0} igual) e acha que mudou {DriftWords(s)}. Confira."
                : $"O app comparou o contorno com a referência: {o:P0} igual. Confira o rosto."
            : img.Method == NpcImage.Reference ? "Pose nova: compare o rosto, o cabelo e as proporções com a referência."
            : "Compare o rosto, o cabelo e as proporções com a referência.";
        cmpCheck.Foreground = Ui.Res<Brush>(img.Suggested is { } sg && sg != Drift.None && img.Review == Core.Review.Pending ? "Accent" : "Muted");
        cmpAsk.Visibility = isRef ? Visibility.Collapsed : Visibility.Visible;
        flagFace.IsChecked = img.Flags.HasFlag(Drift.Face);
        flagSilhouette.IsChecked = img.Flags.HasFlag(Drift.Silhouette);
        flagProportions.IsChecked = img.Flags.HasFlag(Drift.Proportions);

        if (!isRef)
        {
            if (img.Review != Core.Review.Approved) Offer(Ui.IconCheck, "Aprovar", () => SetReview(Core.Review.Approved), primary: true, "É a mesma personagem: entra no conjunto");
            if (img.Suggested is { } sug && sug != Drift.None && img.Flags != sug) Offer(Ui.IconFlag, "Marcar o que o app viu", () => { img.Flags = sug; img.Review = Core.Review.Drifted; book.Touch(npc); RenderSet(); });
            if (img.Axis != NpcSet.Portrait && Reference() is { } refImg)
            {
                var plan = NpcSet.Plan(wb, npc, refImg, img.Axis, [img.OptionId]);
                Offer(Ui.IconRetry, "Refazer" + studio.EstimateSuffix(plan.Jobs), () => Redo(img, plan),
                    tip: "Gera esta variação de novo a partir da referência; esta fica no conjunto até você tirar");
            }
            Offer(Ui.IconStar, "Usar como referência", () => MakeReference(img), tip: "As próximas variações partem desta imagem");
        }
        if (stored is not null) Offer(Ui.IconSparkle, "Usar no estúdio", () => { studio.Pick(stored); Say("A imagem está no estúdio, com os campos de quando foi feita."); });
        if (!isRef) Offer(Ui.IconClose, "Tirar do conjunto", () => RemoveImage(img), tip: "A imagem continua na galeria");
        cmpActions.Visibility = Visibility.Visible;
    }

    static string DriftWords(Drift d) => string.Join(" e ", new[]
    {
        d.HasFlag(Drift.Face) ? "o rosto" : null,
        d.HasFlag(Drift.Silhouette) ? "a silhueta" : null,
        d.HasFlag(Drift.Proportions) ? "as proporções" : null
    }.Where(w => w is not null));

    void Redo(NpcImage img, VariantPlan plan)
    {
        if (npc is null) return;
        if (plan.Jobs.Count == 0) { Say("A referência atual já é assim; nada para refazer."); return; }
        var issue = plan.Jobs.Select(job => studio.JobIssue(job)).FirstOrDefault(reason => reason is not null);
        if (issue is not null) { Say(issue); return; }
        queue.Add(plan.Jobs);
        queue.Start(studio.Model, studio.Quality, j => plan.Jobs.Contains(j));
        SelectJob(plan.Jobs[0]);
        Say($"Refazendo “{img.Label}” a partir da referência.");
    }

    void RemoveImage(NpcImage img)
    {
        if (npc is null) return;
        npc.Images.Remove(img);
        selectedImage = null;
        book.Touch(npc);
        RenderAll();
    }

    /// <summary>Accepts the set: copies the approved images to the NPC's folder. Returns it.</summary>
    string? AcceptSet(bool openFolder)
    {
        if (npc is null || !accept.IsEnabled) return null;
        try
        {
            var folder = NpcSet.Export(npc, store);
            npc.Accepted = DateTimeOffset.Now;
            book.Touch(npc);
            var n = npc.Count(Core.Review.Approved);
            Say($"Conjunto aceito: {n} {(n == 1 ? "imagem" : "imagens")} em {folder}.");
            if (openFolder) Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
            RenderAll();
            return folder;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say("Não deu para salvar o conjunto na pasta: " + e.Message);
            return null;
        }
    }

    static void OpenFile(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    static Border Frame(Image image) => new()
    {
        CornerRadius = new CornerRadius(12),
        Background = Checker(),
        BorderBrush = Ui.Res<Brush>("Line"),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(4),
        Child = image
    };

    internal static DrawingBrush Checker()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Ui.Res<Brush>("Surface"), null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        var squares = new GeometryGroup();
        squares.Children.Add(new RectangleGeometry(new Rect(0, 0, 8, 8)));
        squares.Children.Add(new RectangleGeometry(new Rect(8, 8, 8, 8)));
        group.Children.Add(new GeometryDrawing(Ui.Res<Brush>("Surface2"), null, squares));
        var brush = new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
        brush.Freeze();
        return brush;
    }
}

/// <summary>An NPC in the strip across the top: her reference portrait, her name, and a badge
/// with how many of her images wait for review (or are being made).</summary>
internal sealed class Avatar : Border
{
    readonly Action<Npc> open;
    readonly Border picture = new()
    {
        Width = 58,
        Height = 76,
        CornerRadius = new CornerRadius(10),
        Background = Ui.Res<Brush>("Surface3"),
        HorizontalAlignment = HorizontalAlignment.Center,
        Clip = new RectangleGeometry(new Rect(0, 0, 58, 76), 10, 10)
    };
    readonly Border badge = new()
    {
        Background = Ui.Res<Brush>("Accent"),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(6, 0, 6, 1),
        MinWidth = 18,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(0, -4, 6, 0)
    };
    readonly TextBlock badgeText = new() { FontSize = 11, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
    readonly TextBlock name = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
    Npc? shown;
    string? shownRef;
    bool hover, selected;

    public Avatar(Action<Npc> open)
    {
        this.open = open;
        Width = 92;
        Padding = new Thickness(6, 8, 6, 6);
        Margin = new Thickness(0, 0, 8, 0);
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(1.5);
        Cursor = Cursors.Hand;
        name.Foreground = Ui.Res<Brush>("Ink");
        badgeText.Foreground = Ui.Res<Brush>("AccentInk");
        badge.Child = badgeText;
        Child = new Grid { Children = { new StackPanel { Children = { picture, name } }, badge } };
        MouseLeftButtonUp += (_, _) => { if (shown is not null) open(shown); };
        MouseEnter += (_, _) => { hover = true; Paint(); };
        MouseLeave += (_, _) => { hover = false; Paint(); };
    }

    public void Show(Npc npc, ImageStore store, bool isSelected, int making)
    {
        shown = npc;
        selected = isSelected;
        if (npc.ReferenceId != shownRef || picture.Child is null)
        {
            shownRef = npc.ReferenceId;
            picture.Child = npc.ReferenceId is { } id && store.Get(id) is { } r
                ? new Image { Source = Png.Load(store.ThumbPath(r), 120), Stretch = Stretch.UniformToFill }
                : Ui.Glyph(Ui.IconPerson, 22, "Subtle");
        }
        name.Text = npc.Name.Length > 0 ? npc.Name : "Sem nome";
        var pending = npc.Count(Review.Pending);
        badgeText.Text = making > 0 ? "…" : pending.ToString();
        badge.Visibility = making > 0 || pending > 0 ? Visibility.Visible : Visibility.Collapsed;
        ToolTip = (npc.Role.Length > 0 ? npc.Role + "\n" : "") + (npc.Images.Count == 0 ? "Sem imagens ainda" : NpcWindow.Tally(npc, " · ")) + (making > 0 ? $"\n{making} gerando" : "");
        Paint();
    }

    void Paint()
    {
        Background = Ui.Res<Brush>(selected ? "AccentSoft" : hover ? "Surface2" : "Surface");
        BorderBrush = selected ? Ui.Res<Brush>("Accent") : hover ? Ui.Res<Brush>("Line") : Brushes.Transparent;
    }
}

/// <summary>The first item of the strip: a new NPC from the character on screen.</summary>
internal sealed class NewAvatar : Border
{
    public NewAvatar(Action create)
    {
        Width = 92;
        Padding = new Thickness(6, 8, 6, 6);
        Margin = new Thickness(0, 0, 8, 0);
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(1.5);
        Background = Ui.Res<Brush>("Surface");
        BorderBrush = Brushes.Transparent;
        Cursor = Cursors.Hand;
        ToolTip = "Nova NPC com a personagem da tela: guarda a espécie, o rosto, o cabelo e o corpo de agora, e a roupa como a roupa de sempre dela";
        var plus = new Border
        {
            Width = 58,
            Height = 76,
            CornerRadius = new CornerRadius(10),
            BorderBrush = Ui.Res<Brush>("Line"),
            BorderThickness = new Thickness(1.5),
            Background = Ui.Res<Brush>("Surface2"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = Ui.Glyph(Ui.IconAdd, 20, "Accent")
        };
        var label = new TextBlock { Text = "Nova NPC", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res<Brush>("Accent"), TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        Child = new StackPanel { Children = { plus, label } };
        MouseLeftButtonUp += (_, _) => create();
        MouseEnter += (_, _) => { Background = Ui.Res<Brush>("Surface2"); BorderBrush = Ui.Res<Brush>("Line"); };
        MouseLeave += (_, _) => { Background = Ui.Res<Brush>("Surface"); BorderBrush = Brushes.Transparent; };
    }
}

/// <summary>An image of an NPC's set: the picture, what it shows, and its review in a small pill.
/// The reference carries a star.</summary>
internal sealed class NpcTile : Border
{
    const double PictureW = 132, PictureH = 176;
    static readonly Brush Veil = Frozen(Color.FromArgb(0xD9, 0x13, 0x10, 0x19));

    readonly NpcImage image;
    readonly Border pill, star;
    readonly TextBlock pillText = new() { FontSize = 11 };
    bool hover, selected, isReference;

    public NpcTile(NpcImage image, ImageStore store, Action<NpcImage> select, Action<NpcImage> open)
    {
        this.image = image;
        Width = PictureW + 12;
        Margin = new Thickness(0, 0, 12, 12);
        Padding = new Thickness(5);
        CornerRadius = new CornerRadius(15);
        BorderThickness = new Thickness(1.5);
        Background = Ui.Res<Brush>("Surface2");
        Cursor = Cursors.Hand;

        var stored = store.Get(image.ImageId);
        var picture = new Image { Source = stored is null ? null : Png.Load(store.ThumbPath(stored), 280), Stretch = Stretch.UniformToFill };
        if (picture.Source is { } src && src.Width > src.Height * 1.15) picture.Stretch = Stretch.Uniform;
        pill = new Border
        {
            Background = Veil,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 2, 8, 3),
            Margin = new Thickness(7),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = pillText
        };
        star = new Border
        {
            Background = Veil,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(7, 2, 8, 3),
            Margin = new Thickness(7),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock { Text = Ui.IconStar, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Foreground = Ui.Res<Brush>("Accent"), Margin = new Thickness(0, 2, 5, 0) },
                    new TextBlock { Text = "referência", FontSize = 11, Foreground = Ui.Res<Brush>("Ink") }
                }
            }
        };
        var frame = new Grid
        {
            Width = PictureW,
            Height = PictureH,
            Background = NpcWindow.Checker(),
            Clip = new RectangleGeometry(new Rect(0, 0, PictureW, PictureH), 11, 11)
        };
        frame.Children.Add(Ui.Glyph(Ui.IconPicture, 28, "Subtle"));
        frame.Children.Add(picture);
        frame.Children.Add(pill);
        frame.Children.Add(star);

        var title = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res<Brush>("Ink"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(3, 8, 3, 0), Text = image.Label };
        var kind = new TextBlock { FontSize = 11, Foreground = Ui.Res<Brush>("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(3, 1, 3, 3), Text = NpcSet.AxisName(image.Axis) + (image.Method == NpcImage.Reference ? " · com referência"
            : image.Method == NpcImage.Edit ? " · ajuste"
            : image.Axis == NpcSet.Portrait && NpcSet.Framings.Any(f => f.Id == image.OptionId) ? " · " + NpcSet.FramingName(image.OptionId).ToLowerInvariant() : "") };
        Child = new StackPanel { Children = { frame, title, kind } };

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) open(image);
            else select(image);
        };
        MouseEnter += (_, _) => { hover = true; Paint(); };
        MouseLeave += (_, _) => { hover = false; Paint(); };
    }

    static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public void Update(bool isSelected, bool reference)
    {
        selected = isSelected;
        isReference = reference;
        Paint();
    }

    void Paint()
    {
        BorderBrush = selected ? Ui.Res<Brush>("Accent") : hover ? Ui.Res<Brush>("Subtle") : Ui.Res<Brush>("Line");
        star.Visibility = isReference ? Visibility.Visible : Visibility.Collapsed;
        var suggested = image.Suggested is { } s && s != Drift.None;
        (pillText.Text, var brush) = isReference ? ("", "Ok") : image.Review switch
        {
            Review.Approved => ("Aprovada", "Ok"),
            Review.Drifted => ("Divergiu", "Error"),
            _ when suggested => ("Confira", "Accent"),
            _ => ("A revisar", "Muted")
        };
        pillText.Foreground = Ui.Res<Brush>(brush);
        pill.Visibility = isReference ? Visibility.Collapsed : Visibility.Visible;
        ToolTip = image.Review == Review.Drifted && image.Flags != Drift.None
            ? "Mudou: " + string.Join(", ", Enum.GetValues<Drift>().Where(f => f != Drift.None && image.Flags.HasFlag(f)).Select(f => f switch { Drift.Face => "rosto", Drift.Silhouette => "silhueta", _ => "proporções" }))
            : null;
    }
}
