using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CatgirlStudio.App.Views;

namespace CatgirlStudio.App;

/// <summary>Exercises the workbench visual tree without showing a window or reading the screen.</summary>
internal static class WorkbenchLayoutTest
{
    internal static int Run(string path, Func<MainWindow> create)
    {
        var checks = new List<string>();
        var measurements = new Dictionary<string, object>();
        string? error = null;
        void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
            checks.Add(label);
        }

        try
        {
            var window = create();
            var root = (FrameworkElement)window.Content;
            var columns = Find<WorkbenchColumns>(window).Single();
            var cards = columns.Children.OfType<Border>().ToArray();
            var dividers = columns.Children.OfType<Thumb>().ToArray();
            var toggle = Find<Button>(window.Prompt).Single(button => AutomationProperties.GetName(button) == "Recolher prompt");
            var rail = columns.Children.OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Mostrar prompt");
            Check(!Find<Button>(window).Any(button => button.Content is "Recolher prompt" or "Mostrar prompt"),
                "no duplicate toolbar action");
            var generate = Find<Button>(window.Studio).Single(button =>
                button.Content is Panel { Children: [_, TextBlock label] } && label.Text.StartsWith("Gerar imagem"));
            var promptBox = Find<TextBox>(window.Prompt).Single(box => box.Text == window.Bench.PromptText);
            var poseList = Find<ListBox>(cards[0]).Single();

            Size viewport = default;
            void Arrange()
            {
                root.Measure(viewport);
                root.Arrange(new Rect(viewport));
                root.UpdateLayout();
            }
            void Display(int width, int height, double dpi = 1)
            {
                // Reserve 40 physical pixels for a taskbar and 16 by 39 for the window frame.
                VisualTreeHelper.SetRootDpi(root, new DpiScale(dpi, dpi));
                viewport = new Size((width - 16) / dpi, (height - 79) / dpi);
                Arrange();
            }
            double[] Widths() => cards.Select(card => card.Visibility == Visibility.Collapsed ? 0 : card.ActualWidth).ToArray();
            void Snapshot(string name)
            {
                Check(cards.Where(card => card.Visibility == Visibility.Visible).All(card => card.ActualWidth > 0), name + " visible card widths");
                var studioRight = cards[3].TranslatePoint(new Point(cards[3].ActualWidth, 0), columns).X;
                Check(Near(studioRight, columns.ActualWidth), name + " generation card reaches the viewport edge");
                Check(generate.ActualWidth > 140 && generate.ActualHeight >= 26, name + " generation control fits");
                Check(LayoutInformation.GetLayoutSlot(poseList).Height >= 60, name + " leaves room for the pose list");
                if (!columns.PromptCollapsed)
                    Check(LayoutInformation.GetLayoutSlot(promptBox).Height >= 90, name + " leaves room for readable prompt text");
                measurements[name] = new { width = viewport.Width, height = viewport.Height, columns = Widths(), dpi = VisualTreeHelper.GetDpi(root).PixelsPerInchX };
                App.Snap(window, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, name + ".png"));
            }
            void Resize(int divider, double delta)
            {
                dividers[divider].RaiseEvent(new DragDeltaEventArgs(delta, 0) { RoutedEvent = Thumb.DragDeltaEvent });
                Arrange();
            }
            void Reset(Thumb grip)
            {
                var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                    { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent };
                typeof(MouseButtonEventArgs).GetProperty(nameof(MouseButtonEventArgs.ClickCount))!.SetValue(click, 2);
                grip.RaiseEvent(click);
                Arrange();
            }

            foreach (var (w, h, dpi) in new[] { (2560, 1080, 1.0), (1920, 1080, 1.0), (1600, 900, 1.0),
                (1366, 768, 1.0), (1280, 720, 1.0), (1920, 1080, 1.5), (1280, 720, 1.25) })
            {
                Display(w, h, dpi);
                Snapshot($"layout-{w}x{h}-{dpi * 100:0}pct");
                var headerX = toggle.TranslatePoint(new Point(toggle.ActualWidth, 0), cards[2]).X;
                Check(headerX > cards[2].ActualWidth - 48 && headerX <= cards[2].ActualWidth,
                    $"chevron fits the prompt header at {w}x{h} {dpi}");
                var expandedWidths = Widths();
                toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Arrange();
                Check(rail.Visibility == Visibility.Visible && Near(rail.ActualWidth, 30) &&
                    Near(rail.ActualHeight, columns.ActualHeight) && rail.ToolTip as string == "Prompt" &&
                    cards[1].ActualWidth > expandedWidths[1], $"full height prompt rail at {w}x{h} {dpi}");
                // The offscreen window is detached from the desktop input source.
                // Check the foremost visual at each point in the entire column panel.
                foreach (var y in new[] { 12.0, rail.ActualHeight / 2, rail.ActualHeight - 12 })
                {
                    var point = rail.TranslatePoint(new Point(15, y), columns);
                    var hit = VisualTreeHelper.HitTest(columns, point)?.VisualHit;
                    Check(rail.IsEnabled && rail.IsHitTestVisible && hit != null && (hit == rail || rail.IsAncestorOf(hit)),
                        $"rail hit at {y} for {w}x{h} {dpi}");
                }
                if (w == 1920 && dpi == 1) Snapshot("rail-1920");
                rail.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Arrange();
                Check(rail.Visibility == Visibility.Collapsed && Widths().SequenceEqual(expandedWidths),
                    $"previous widths restored at {w}x{h} {dpi}");
            }

            var provider = Find<ComboBox>(window.Studio).Single(control => AutomationProperties.GetName(control) == "Provedor de imagens");
            var seed = Find<TextBox>(window.Studio).Single(control => AutomationProperties.GetName(control) == "Seed da GPU local");
            var dice = Find<Button>(window.Studio).Single(control => AutomationProperties.GetName(control) == "Sortear seed");
            var seedLock = Find<ToggleButton>(window.Studio).Single(control => AutomationProperties.GetName(control) == "Travar seed");
            var count = Find<ComboBox>(window.Studio).Single(control => AutomationProperties.GetName(control) == "Quantidade de imagens");
            var cloudQuality = Find<ComboBox>(window.Studio).Single(control => AutomationProperties.GetName(control) == "Qualidade OpenAI");
            var previousProvider = provider.SelectedItem;
            Ui.Select(provider, item => item is KeyValuePair<string, string> pair && pair.Key == "local");
            const string longSeed = "18446744073709551615";
            seed.Text = longSeed;
            seedLock.IsChecked = true;
            foreach (double dpi in new[] { 1.0, 1.25 })
            {
                Display(1280, 720, dpi);
                var countStart = count.TranslatePoint(new Point(), window.Studio);
                var lockEnd = seedLock.TranslatePoint(new Point(seedLock.ActualWidth, 0), window.Studio);
                Check(seed.ActualWidth >= 75 && dice.ActualWidth >= 26 && seedLock.ActualWidth >= 26 && count.ActualWidth >= 70 &&
                    lockEnd.X < countStart.X && Math.Abs(lockEnd.Y - countStart.Y) < 10 &&
                    seed.ToolTip?.ToString()?.Contains(longSeed) == true &&
                    ((FrameworkElement)LogicalTreeHelper.GetParent(cloudQuality)).Visibility == Visibility.Collapsed,
                    $"the seed, dice, lock and image count share a compact row with the full seed available at {dpi * 100:0}% DPI");
                Snapshot($"layout-local-seed-1280x720-{dpi * 100:0}pct");
            }
            provider.SelectedItem = previousProvider;

            Display(1920, 1080);
            var defaults = Widths();
            for (int i = 0; i < dividers.Length; i++)
            {
                dividers[i].RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                foreach (var delta in new[] { 10000.0, -10000.0 })
                {
                    var before = Widths();
                    Resize(i, delta);
                    var after = Widths();
                    Check(Math.Sign(after[i] - before[i]) == Math.Sign(delta) &&
                        Near(after[i] + after[i + 1], before[i] + before[i + 1]) &&
                        after.Where((_, j) => j != i && j != i + 1).SequenceEqual(before.Where((_, j) => j != i && j != i + 1)),
                        $"divider {i + 1} moves only neighbors toward {Math.Sign(delta)}");
                    Resize(i, delta);
                    Check(Widths().SequenceEqual(after), $"divider {i + 1} stops at the limit toward {Math.Sign(delta)}");
                    if (i == dividers.Length - 1) Snapshot(delta > 0 ? "divider-grow-prompt" : "divider-grow-generation");
                }
                dividers[i].RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
                Reset(dividers[i]);
                Check(Widths().Zip(defaults).All(pair => Near(pair.First, pair.Second)), $"divider {i + 1} restores default widths");
            }

            Display(2560, 1080);
            Resize(2, 300);
            dividers[2].RaiseEvent(new DragCompletedEventArgs(300, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            var savedPrompt = Layout.Get("prompt", 0, 0, 1000);
            Check(savedPrompt > 500, "ultrawide layout saved a wide prompt");
            Display(1280, 720);
            Snapshot("resize-from-ultrawide");
            Check(Layout.Get("prompt", 0, 0, 1000) == savedPrompt, "shrinking keeps the saved preference");
            var reopened = create();
            var small = (FrameworkElement)reopened.Content;
            small.Measure(viewport);
            small.Arrange(new Rect(viewport));
            small.UpdateLayout();
            var reopenedColumns = Find<WorkbenchColumns>(reopened).Single();
            var reopenedStudio = reopenedColumns.Children.OfType<Border>().Last();
            Check(Near(reopenedStudio.TranslatePoint(new Point(reopenedStudio.ActualWidth, 0), reopenedColumns).X, reopenedColumns.ActualWidth),
                "a small window reopens the ultrawide preferences with the generation card visible");
            App.Snap(reopened, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "reopen-small.png"));

            window.Bench.MarkSent();
            window.Bench.SetValue("eyeColor", "amber");
            window.Bench.EditPrompt("A manual prompt\nwith a second line.");
            window.Prompt.TypeEdit("A manual quick edit.");
            var editor = Find<TextBox>(window.Prompt).Single(box => box.Text == window.Bench.PromptText);
            editor.Select(2, 6);
            var priorWidth = cards[2].ActualWidth;
            toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Arrange();
            Check(columns.PromptCollapsed && dividers[2].Visibility == Visibility.Collapsed, "prompt collapses with no orphan divider");
            Snapshot("prompt-collapsed");
            var restored = Find<WorkbenchColumns>(create()).Single();
            using var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppPaths.Data, "layout.json")));
            Check(restored.PromptCollapsed && restored.Children.OfType<Button>().Single().Visibility == Visibility.Visible &&
                saved.RootElement.GetProperty("promptCollapsed").GetDouble() == 1, "saved rail survives opening a new window");
            rail.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Arrange();
            Check(Near(cards[2].ActualWidth, priorWidth) && !Find<WorkbenchColumns>(create()).Single().PromptCollapsed,
                "saved user width and expanded preference restored");
            Check(!columns.PromptCollapsed && editor.SelectionStart == 2 && editor.SelectionLength == 6 &&
                editor.Text == window.Bench.PromptText && window.Prompt.EditText == "A manual quick edit.",
                "prompt reopens with the editor, selected text and quick edit intact");
            Snapshot("prompt-restored");

            Display(1920, 1080);
            var grip = Find<Thumb>(window.Prompt).Single(thumb => AutomationProperties.GetName(thumb) == "Ajustar altura do texto do prompt");
            var originalHeight = editor.ActualHeight;
            var originalWidths = Widths();
            var gripViewport = (ScrollViewer)window.Prompt.Content;
            void ResizePrompt(double delta)
            {
                grip.RaiseEvent(new DragDeltaEventArgs(0, delta) { RoutedEvent = Thumb.DragDeltaEvent });
                Arrange();
            }
            grip.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            ResizePrompt(170);
            var expanded = editor.ActualHeight;
            Check(expanded > originalHeight + 120 && Widths().SequenceEqual(originalWidths) && gripViewport.ScrollableHeight > 0,
                "corner grip grows the text area while keeping the other sections scrollable");
            var quickEdit = Find<TextBox>(window.Prompt).Single(box => box.Text == "A manual quick edit.");
            Check(LayoutInformation.GetLayoutSlot(quickEdit).Height >= 90, "the expanded prompt leaves the quick edit its full height");
            Snapshot("prompt-expanded");
            ResizePrompt(-70);
            Check(editor.ActualHeight < expanded - 50, "corner grip shrinks the text area");
            grip.RaiseEvent(new DragCompletedEventArgs(0, 100, false) { RoutedEvent = Thumb.DragCompletedEvent });
            Check(Layout.Get("promptSplitHeight", 0, 0, 10000) > 0, "corner grip saves the chosen height");
            Reset(grip);
            Check(Near(editor.ActualHeight, originalHeight), "corner grip double-click restores the original height");
        }
        catch (Exception failure) { error = failure.ToString(); }
        File.WriteAllText(path, JsonSerializer.Serialize(new { success = error is null, checks, measurements, error },
            new JsonSerializerOptions { WriteIndented = true }));
        return error is null ? 0 : 1;
    }

    static bool Near(double a, double b) => Math.Abs(a - b) <= 1.1;

    static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(child =>
            child is T match ? new[] { match }.Concat(Find<T>(child)) : Find<T>(child));
}
