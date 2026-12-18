using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace CatgirlsStudio.App.Views;

/// <summary>The sizes the user dragged (column widths, panel splits), kept in layout.json.</summary>
internal static class Layout
{
    static string FilePath => Path.Combine(AppPaths.Data, "layout.json");
    static Dictionary<string, double>? values;

    static Dictionary<string, double> Values
    {
        get
        {
            if (values != null) return values;
            values = [];
            try
            {
                if (File.Exists(FilePath))
                    values = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(FilePath)) ?? [];
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
            return values;
        }
    }

    public static double Get(string key, double fallback, double min, double max) =>
        Values.TryGetValue(key, out var v) && double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

    public static void Set(params (string Key, double Value)[] entries)
    {
        foreach (var (k, v) in entries) Values[k] = Math.Round(v, 3);
        try
        {
            Directory.CreateDirectory(AppPaths.Data);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Values));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static void Forget()
    {
        Values.Clear();
        try { File.Delete(FilePath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static GridSplitter RowSplitter(Action dragged)
    {
        var s = new GridSplitter
        {
            Style = Ui.Style("SplitterH"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Rows,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            Cursor = Cursors.SizeNS,
            ToolTip = "Arraste para ajustar · clique duas vezes para voltar ao padrão"
        };
        s.DragCompleted += (_, _) => dragged();
        return s;
    }

    /// <summary>Two rows sharing the height in a proportion the user drags; returns the ratio of
    /// the top one when asked to save.</summary>
    public static ScrollViewer SplitRows(string key, Grid top, Grid bottom, double defaultTop, double minTop, double minBottom,
        Thumb? resizeTop = null)
    {
        var grid = new Grid();
        var ratio = Get(key, defaultTop, 0.15, 0.85);
        var a = new RowDefinition { Height = new GridLength(ratio, GridUnitType.Star), MinHeight = minTop };
        var b = new RowDefinition { Height = new GridLength(1 - ratio, GridUnitType.Star), MinHeight = minBottom };
        grid.RowDefinitions.Add(a);
        const double gap = 14;
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(gap) });
        grid.RowDefinitions.Add(b);
        var heightKey = key + "Height";
        double preferredHeight = resizeTop is null ? 0 : Get(heightKey, 0, 0, double.MaxValue);
        var scroll = new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        // Let wrapped actions and diagnostics take space in the outer scroll area.
        static double RequiredHeight(Grid panel) => panel.RowDefinitions.Sum(row =>
            row.Height.IsAuto ? row.ActualHeight : row.MinHeight);
        double TopLimit() => Math.Max(a.MinHeight, scroll.ActualHeight - gap - 32);
        void FitHeight()
        {
            a.MinHeight = Math.Max(minTop, RequiredHeight(top));
            b.MinHeight = Math.Max(minBottom, RequiredHeight(bottom));
            double topHeight = preferredHeight == 0 ? a.MinHeight : Math.Clamp(preferredHeight, a.MinHeight, TopLimit());
            if (preferredHeight > 0) a.Height = new GridLength(topHeight);
            grid.Height = Math.Max(topHeight + gap + b.MinHeight, scroll.ActualHeight);
        }
        void RestoreRatio(double topRatio)
        {
            preferredHeight = 0;
            a.Height = new GridLength(topRatio, GridUnitType.Star);
            b.Height = new GridLength(1 - topRatio, GridUnitType.Star);
            FitHeight();
            if (resizeTop is null) Set((key, topRatio));
            else Set((key, topRatio), (heightKey, 0));
        }
        var splitter = RowSplitter(() =>
        {
            if (preferredHeight > 0)
            {
                preferredHeight = a.ActualHeight;
                FitHeight();
                Set((heightKey, preferredHeight));
                return;
            }
            var total = a.ActualHeight + b.ActualHeight;
            if (total > 0) Set((key, a.ActualHeight / total));
        });
        splitter.MouseDoubleClick += (_, _) => RestoreRatio(defaultTop);
        if (resizeTop is not null)
        {
            double beforeDrag = 0;
            void Resize(double delta)
            {
                preferredHeight = Math.Clamp(a.ActualHeight + delta, minTop, TopLimit());
                b.Height = new GridLength(1, GridUnitType.Star);
                FitHeight();
                grid.UpdateLayout();
            }
            resizeTop.DragStarted += (_, _) => beforeDrag = preferredHeight;
            resizeTop.DragDelta += (_, e) => Resize(e.VerticalChange);
            resizeTop.DragCompleted += (_, e) =>
            {
                if (e.Canceled)
                {
                    preferredHeight = beforeDrag;
                    if (preferredHeight == 0) RestoreRatio(Get(key, defaultTop, 0.15, 0.85));
                    else FitHeight();
                }
                else Set((heightKey, preferredHeight));
            };
            resizeTop.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount != 2) return;
                RestoreRatio(defaultTop);
                e.Handled = true;
            };
            resizeTop.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Home) RestoreRatio(defaultTop);
                else if (e.Key is Key.Up or Key.Down)
                {
                    Resize(e.Key == Key.Up ? -16 : 16);
                    Set((heightKey, preferredHeight));
                }
                else return;
                e.Handled = true;
            };
        }
        Grid.SetRow(top, 0);
        Grid.SetRow(splitter, 1);
        Grid.SetRow(bottom, 2);
        grid.Children.Add(top);
        grid.Children.Add(splitter);
        grid.Children.Add(bottom);
        FitHeight();
        foreach (var panel in new[] { top, bottom })
            foreach (FrameworkElement child in panel.Children)
                child.SizeChanged += (_, _) => FitHeight();
        scroll.SizeChanged += (_, _) => FitHeight();
        return scroll;
    }
}

/// <summary>Fits the saved workbench widths to the viewport and transfers drag space between neighbors.</summary>
internal sealed class WorkbenchColumns : Panel
{
    const int Sheet = 1, Prompt = 2;
    const double RailWidth = 30;
    readonly Button promptRail = new()
    {
        Style = Ui.Style("Icon"), Content = "\uE76B", ToolTip = "Prompt",
        Margin = new Thickness(0), Width = RailWidth, Height = double.NaN,
        VerticalAlignment = VerticalAlignment.Stretch
    };
    static readonly (string Key, double Default, double Min, double CompactMin, double Max)[] Columns =
    [
        ("poses", 268, 220, 166, 520), ("sheet", 440, 440, 308, double.PositiveInfinity),
        ("prompt", 438, 340, 250, 1000), ("studio", 458, 360, 300, 1100)
    ];
    readonly Border[] cards;
    readonly Thumb[] splitters;
    double[] preferred = Columns.Select(column => Layout.Get(column.Key, column.Default, 0, column.Max)).ToArray();
    double[]? beforeDrag;
    double gap = 12;

    public bool PromptCollapsed { get; private set; }

    public WorkbenchColumns(params Border[] cards)
    {
        this.cards = cards;
        ClipToBounds = true;
        AutomationProperties.SetName(promptRail, "Mostrar prompt");
        promptRail.Click += (_, _) => TogglePrompt();
        foreach (var card in cards)
        {
            Children.Add(card);
            if (card == cards[Prompt]) Children.Add(promptRail);
        }
        splitters = [MakeSplitter(0), MakeSplitter(1), MakeSplitter(2)];
        SetPromptCollapsed(Layout.Get("promptCollapsed", 0, 0, 1) == 1);
    }

    Thumb MakeSplitter(int left)
    {
        var splitter = new Thumb
        {
            Style = Ui.Style("SplitterV"), Cursor = Cursors.SizeWE,
            ToolTip = "Arraste ou use as setas para ajustar · clique duas vezes para voltar ao padrão"
        };
        AutomationProperties.SetName(splitter, $"Ajustar largura após {(left == 0 ? "Poses" : left == Sheet ? "Personagem e cena" : "Prompt")}");
        splitter.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2) return;
            ResetWidths();
            e.Handled = true;
        };
        splitter.DragStarted += (_, _) => beforeDrag = (double[])preferred.Clone();
        splitter.DragDelta += (_, e) => MoveWidth(left, e.HorizontalChange);
        splitter.DragCompleted += (_, e) =>
        {
            if (e.Canceled && beforeDrag is { } original)
            {
                preferred = original;
                InvalidateMeasure();
            }
            else SaveWidths();
            beforeDrag = null;
        };
        splitter.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right)) return;
            MoveWidth(left, e.Key == Key.Left ? -12 : 12);
            SaveWidths();
            e.Handled = true;
        };
        Children.Add(splitter);
        return splitter;
    }

    public void TogglePrompt()
    {
        SetPromptCollapsed(!PromptCollapsed);
        Layout.Set(("promptCollapsed", PromptCollapsed ? 1 : 0));
        if (PromptCollapsed) promptRail.Focus();
        else if (cards[Prompt].Child is PromptPanel panel) panel.CollapseButton.Focus();
    }

    public void SetDensity(double density)
    {
        gap = 8 + 4 * density;
        foreach (var card in cards)
            card.Padding = new Thickness(10 + 8 * density, 10 + 6 * density, 10 + 8 * density, 10 + 6 * density);
        InvalidateMeasure();
    }

    void SetPromptCollapsed(bool collapsed)
    {
        PromptCollapsed = collapsed;
        promptRail.Visibility = collapsed ? Visibility.Visible : Visibility.Collapsed;
        cards[Prompt].Visibility = splitters[Prompt].Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        InvalidateMeasure();
    }

    void SaveWidths() => Layout.Set(Columns.Select((column, i) => (column.Key, preferred[i]))
        .Where((_, i) => i != Sheet).ToArray());

    void ResetWidths()
    {
        preferred = Columns.Select(column => column.Default).ToArray();
        SaveWidths();
        InvalidateMeasure();
    }

    double[] Minimums(double width)
    {
        double room = Math.Clamp((width - 1070) / 450, 0, 1);
        var minima = Columns.Select(column => column.CompactMin + (column.Min - column.CompactMin) * room).ToArray();
        if (PromptCollapsed) minima[Prompt] = 0;
        double total = minima.Sum();
        if (total > width)
            for (int i = 0; i < minima.Length; i++) minima[i] *= width / total;
        return minima;
    }

    // A collapsed prompt keeps one draggable gap and a passive gutter after the rail.
    double ColumnSpace(double width) => Math.Max(0, width - 3 * gap - (PromptCollapsed ? RailWidth : 0));

    double[] Fit(double space, double[] minima)
    {
        var widths = preferred.Select((width, i) => Math.Clamp(width, minima[i], Columns[i].Max)).ToArray();
        if (PromptCollapsed) widths[Prompt] = 0;
        widths[Sheet] = minima[Sheet];
        double excess = widths.Sum() - space;
        if (excess > 0)
        {
            double flexible = widths.Sum() - minima.Sum();
            if (flexible > 0)
                for (int i = 0; i < widths.Length; i++)
                    widths[i] -= (widths[i] - minima[i]) * Math.Min(1, excess / flexible);
        }
        widths[Sheet] += Math.Max(0, space - widths.Sum());
        return widths;
    }

    void MoveWidth(int left, double delta)
    {
        var right = left == Sheet && PromptCollapsed ? Prompt + 1 : left + 1;
        double space = ColumnSpace(ActualWidth);
        var minima = Minimums(space);
        var widths = Fit(space, minima);
        double lower = Math.Max(minima[left] - widths[left], widths[right] - Columns[right].Max);
        double upper = Math.Min(widths[right] - minima[right], Columns[left].Max - widths[left]);
        double move = Math.Clamp(delta, Math.Min(lower, 0), Math.Max(upper, 0));
        if (move == 0) return;
        widths[left] += move;
        widths[right] -= move;
        if (PromptCollapsed) widths[Prompt] = preferred[Prompt];
        preferred = widths;
        InvalidateMeasure();
        UpdateLayout();
    }

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsFinite(available.Width) ? available.Width : 1760;
        promptRail.Measure(new Size(RailWidth, available.Height));
        var space = ColumnSpace(width);
        var widths = Fit(space, Minimums(space));
        for (int i = 0; i < cards.Length; i++)
        {
            cards[i].Measure(new Size(widths[i], available.Height));
            if (i < splitters.Length) splitters[i].Measure(new Size(gap, available.Height));
        }
        return new Size(width, cards.Max(card => card.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var space = ColumnSpace(finalSize.Width);
        var widths = Fit(space, Minimums(space));
        double x = 0;
        for (int i = 0; i < cards.Length; i++)
        {
            if (i == Prompt && PromptCollapsed)
            {
                promptRail.Arrange(new Rect(x, 0, RailWidth, finalSize.Height));
                x += RailWidth + gap;
                continue;
            }
            cards[i].Arrange(new Rect(x, 0, widths[i], finalSize.Height));
            x += widths[i];
            if (i >= splitters.Length) continue;
            splitters[i].Arrange(new Rect(x, 0, gap, finalSize.Height));
            x += gap;
        }
        return finalSize;
    }
}
