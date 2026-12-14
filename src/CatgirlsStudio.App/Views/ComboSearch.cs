using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.App.Views;

/// <summary>
/// Long option lists in a combo: a header above each group, and a search box at the top of
/// the open list that filters as you type. Case and accents don't matter ("tranca" finds
/// "Trança"), and a group's name finds the whole group ("escola"). Enter picks the first match,
/// the down arrow walks into the list. The box lives in the ComboBox template (Theme.xaml).
/// </summary>
internal static class ComboSearch
{
    /// <summary>Tag of a group header item (shown, never selected).</summary>
    public static readonly object Header = new();

    /// <summary>Lists from this many options get the search box.</summary>
    public const int SearchFrom = 12;

    /// <summary>Adds the items, with a header before each group when there is more than one
    /// group. Groups come in the order they first appear; items without a group come first,
    /// without a header.</summary>
    public static void Fill(ComboBox c, IEnumerable<(ComboBoxItem Item, string? Group)> items)
    {
        var list = items.ToList();
        var groups = list.Select(x => x.Group).Distinct().ToList();
        if (groups.Count < 2) foreach (var (item, _) in list) c.Items.Add(item);
        else
        {
            if (groups.Remove(null)) groups.Insert(0, null);
            foreach (var g in groups)
            {
                if (g is not null) c.Items.Add(new ComboBoxItem { Content = g, Tag = Header, Style = Ui.Style("ComboHeader") });
                foreach (var (item, _) in list.Where(x => x.Group == g)) c.Items.Add(item);
            }
        }
        if (list.Count(x => !IsAction(x.Item)) >= SearchFrom) Enable(c);
    }

    /// <summary>Picks that are actions, not options ("Outra cor…", "Personalizado…"): always shown.</summary>
    static bool IsAction(ComboBoxItem item) => item.Tag == Ui.PickColor || item.Tag is PromptEngine.Custom;

    static string LabelOf(ComboBoxItem item) => item.Content switch
    {
        string s => s,
        ColorItem ci => ci.Pt,
        _ => ""
    };

    static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    /// <summary>Shows the items that match (and their headers); returns how many options match.</summary>
    public static int Filter(ComboBox c, string query)
    {
        var q = Fold(query.Trim());
        var items = c.Items.Cast<ComboBoxItem>().ToList();
        var matches = 0;
        for (var i = 0; i < items.Count;)
        {
            // one group: its header (if any) and the items up to the next header
            var head = items[i].Tag == Header ? items[i++] : null;
            var start = i;
            while (i < items.Count && items[i].Tag != Header) i++;
            var wholeGroup = head is not null && q.Length > 0 && Fold((string)head.Content).Contains(q);
            var any = false;
            for (var k = start; k < i; k++)
            {
                var item = items[k];
                var action = IsAction(item);
                var show = q.Length == 0 || action || wholeGroup || Fold(LabelOf(item)).Contains(q);
                item.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (show && !action) { any = true; matches++; }
            }
            if (head is not null) head.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        }
        if (c.Template?.FindName("NoMatch", c) is FrameworkElement none) none.Visibility = matches == 0 && q.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (c.Template?.FindName("ListScroll", c) is ScrollViewer scroll) scroll.ScrollToTop();
        return matches;
    }

    static ComboBoxItem? FirstMatch(ComboBox c) =>
        c.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag != Header && !IsAction(i) && i.Visibility == Visibility.Visible);

    static void Enable(ComboBox c)
    {
        TextBox? box = null;
        c.DropDownOpened += (_, _) =>
        {
            if (box is null)
            {
                box = c.Template?.FindName("Search", c) as TextBox;
                if (box is null) return;
                box.TextChanged += (_, _) => Filter(c, box.Text);
                box.PreviewKeyDown += (_, e) =>
                {
                    switch (e.Key)
                    {
                        case Key.Enter when FirstMatch(c) is { } first:
                            c.SelectedItem = first;
                            c.IsDropDownOpen = false;
                            e.Handled = true;
                            break;
                        case Key.Down when FirstMatch(c) is { } first:
                            first.Focus();
                            e.Handled = true;
                            break;
                        case Key.Escape:
                            c.IsDropDownOpen = false;
                            e.Handled = true;
                            break;
                    }
                };
            }
            box.Visibility = Visibility.Visible;
            if (box.Text.Length > 0) box.Text = "";
            // after the combo has moved focus to the selected item
            c.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(box));
        };
        c.DropDownClosed += (_, _) =>
        {
            if (box is { Text.Length: > 0 }) box.Text = "";
        };
    }
}
