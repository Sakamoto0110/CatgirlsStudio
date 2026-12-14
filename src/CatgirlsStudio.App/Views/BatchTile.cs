using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CatgirlsStudio.App.Studio;

namespace CatgirlsStudio.App.Views;

/// <summary>A batch job on the contact sheet: its picture once ready, an icon of what it varies
/// until then, its number, and its state in a small pill. Retry and remove sit on the picture.</summary>
internal sealed class BatchTile : Border
{
    const double PictureW = 132, PictureH = 176;
    static readonly Brush Veil = Frozen(Color.FromArgb(0xD9, 0x13, 0x10, 0x19));

    public BatchJob Job { get; }
    readonly ImageStore store;
    readonly Image picture = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock placeholder;
    readonly Border pill;
    readonly TextBlock pillText = new() { FontSize = 11 };
    readonly Grid runBar;
    readonly TranslateTransform runMove = new();
    readonly Button retry, remove;
    readonly TextBlock title, kind;
    StoredImage? shown;
    JobState? animated;
    bool hover;

    public BatchTile(BatchJob job, ImageStore store, Action<BatchJob> select, Action<BatchJob> open, Action<BatchJob> retryJob, Action<BatchJob> removeJob)
    {
        Job = job;
        this.store = store;
        Width = PictureW + 12;
        Margin = new Thickness(0, 0, 12, 12);
        Padding = new Thickness(5);
        CornerRadius = new CornerRadius(15);
        BorderThickness = new Thickness(1.5);
        Background = Ui.Res<Brush>("Surface2");
        Cursor = Cursors.Hand;

        placeholder = Ui.Glyph(GlyphOf(job.Axis), 30, "Subtle");

        var number = new Border
        {
            Background = Veil,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(7, 1, 7, 2),
            Margin = new Thickness(7),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = job.Number.ToString(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res<Brush>("Ink") }
        };
        if (job.IsEdit) ((TextBlock)number.Child).Text += job.UsesReference ? "  ·  referência" : "  ·  ajuste";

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

        // while generating: a short accent glow sweeping along the bottom edge
        var glow = new Border
        {
            Width = 46,
            CornerRadius = new CornerRadius(1.5),
            Background = Ui.Res<Brush>("Accent"),
            HorizontalAlignment = HorizontalAlignment.Left,
            RenderTransform = runMove
        };
        runBar = new Grid { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, ClipToBounds = true, Background = Ui.Res<Brush>("AccentSoft") };
        runBar.Children.Add(glow);

        retry = TileButton(Ui.IconRetry, "Tentar de novo só esta", () => retryJob(job));
        remove = TileButton(Ui.IconClose, "Tirar da fila (a imagem pronta continua na galeria)", () => removeJob(job));
        var corner = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(5) };
        corner.Children.Add(retry);
        corner.Children.Add(remove);

        var frame = new Grid
        {
            Width = PictureW,
            Height = PictureH,
            Background = Ui.Res<Brush>("Surface3"),
            Clip = new RectangleGeometry(new Rect(0, 0, PictureW, PictureH), 11, 11)
        };
        foreach (var layer in new UIElement[] { placeholder, picture, runBar, number, pill, corner }) frame.Children.Add(layer);

        title = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res<Brush>("Ink"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(3, 8, 3, 0), Text = job.Label };
        kind = new TextBlock { FontSize = 11, Foreground = Ui.Res<Brush>("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(3, 1, 3, 3), Text = job.Kind };
        Child = new StackPanel { Children = { frame, title, kind } };

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2 && Job.Image is not null) open(Job);
            else select(Job);
        };
        MouseEnter += (_, _) => { hover = true; Update(selected); };
        MouseLeave += (_, _) => { hover = false; Update(selected); };
    }

    bool selected;

    static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    static string GlyphOf(string axis) => axis switch
    {
        Variants.Expression => Ui.IconFace,
        Variants.Pose => Ui.IconPerson,
        Variants.Background => Ui.IconPicture,
        Variants.Outfit => Ui.IconPalette,
        Variants.Repeat => Ui.IconRepeat,
        NpcSet.Portrait => Ui.IconPerson,
        _ => Ui.IconSparkle
    };

    static Button TileButton(string glyph, string tip, Action click)
    {
        var b = Ui.Icon(glyph, tip, (_, _) => click());
        b.Width = b.Height = 26;
        b.FontSize = 11;
        b.Margin = new Thickness(4, 0, 0, 0);
        b.Background = Veil;
        b.BorderBrush = Brushes.Transparent;
        b.Foreground = Ui.Res<Brush>("Ink");
        return b;
    }

    /// <summary>Text of a state, as the tile and the details panel say it.</summary>
    public static string StateText(BatchJob j) => j.State switch
    {
        JobState.Waiting => "Aguardando",
        JobState.Queued => "Na fila",
        JobState.Running => $"Gerando  {j.Seconds} s",
        JobState.Done => "Pronta",
        _ => "Falhou"
    };

    public static Brush StateBrush(BatchJob j) => Ui.Res<Brush>(j.State switch
    {
        JobState.Running => "Accent",
        JobState.Done => "Ok",
        JobState.Failed => "Error",
        _ => "Muted"
    });

    public void Update(bool isSelected)
    {
        selected = isSelected;
        var state = Job.State;
        BorderBrush = selected ? Ui.Res<Brush>("Accent") : hover ? Ui.Res<Brush>("Subtle") : Ui.Res<Brush>("Line");

        if (Job.Image is { } img && !ReferenceEquals(img, shown))
        {
            shown = img;
            picture.Source = Png.Load(store.ThumbPath(img), 280);
            // wide wallpapers show whole; portraits fill the tile
            picture.Stretch = picture.Source is { } src && src.Width > src.Height * 1.15 ? Stretch.Uniform : Stretch.UniformToFill;
        }
        picture.Visibility = Job.Image is null ? Visibility.Collapsed : Visibility.Visible;
        placeholder.Text = state == JobState.Failed ? Ui.IconError : GlyphOf(Job.Axis);
        placeholder.Foreground = Ui.Res<Brush>(state == JobState.Failed ? "Error" : "Subtle");

        pill.Visibility = state == JobState.Done ? Visibility.Collapsed : Visibility.Visible;
        pillText.Text = StateText(Job);
        pillText.Foreground = StateBrush(Job);
        runBar.Visibility = state == JobState.Running ? Visibility.Visible : Visibility.Collapsed;
        retry.Visibility = state == JobState.Failed ? Visibility.Visible : Visibility.Collapsed;
        remove.Visibility = hover && state != JobState.Running ? Visibility.Visible : Visibility.Collapsed;
        ToolTip = Job.Error;

        if (animated != state)
        {
            animated = state;
            var running = state == JobState.Running;
            runMove.BeginAnimation(TranslateTransform.XProperty, running
                ? new DoubleAnimation(-46, PictureW, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } }
                : null);
            placeholder.BeginAnimation(OpacityProperty, running
                ? new DoubleAnimation(1, 0.35, TimeSpan.FromSeconds(0.9)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }
                : null);
            placeholder.Opacity = state == JobState.Waiting ? 0.75 : 1;
        }
    }

    /// <summary>Once a second while generating: the seconds in the pill.</summary>
    public void Tick()
    {
        if (Job.State == JobState.Running) pillText.Text = StateText(Job);
    }
}
