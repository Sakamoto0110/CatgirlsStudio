using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using CatgirlsStudio.App.Studio;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.App.Views;

/// <summary>Generate, edit, upscale, and browse recent images.
/// The "Lote" button next to "Gerar" opens the batch window.</summary>
internal sealed class StudioPanel : UserControl
{
    static string SettingsFile => Path.Combine(AppPaths.Data, "studio.json");
    const int GalleryLimit = 60;

    readonly Workbench wb;
    readonly IImageApi api;
    readonly ImageStore store;
    readonly Generation gen;
    readonly PromptPanel promptPanel;
    readonly Action<ProcessStartInfo>? openShell;
    readonly ComboBox cloudModel, quality, count;
    readonly FrameworkElement qualityCell;
    readonly Grid generationRow;
    readonly Button generate, batchButton;
    readonly Button openImage, outputButton;
    readonly MenuItem resetOutput;
    BatchWindow? batchWindow;
    readonly TextBlock providerNote = Ui.Text("", "Small", new Thickness(0, 6, 0, 0));
    readonly TextBlock message = Ui.Text("", "Small", new Thickness(0, 2, 0, 10));
    readonly TextBlock upscaleWarning = Ui.Text("", "Small");
    readonly Button showDiagnostic = Ui.Button("Ver detalhes");
    readonly TextBox diagnostic = new() { Style = Ui.Style("Code"), Height = 78, Margin = new Thickness(0, 4, 0, 0) };
    readonly StackPanel upscaleProblem = new() { Visibility = Visibility.Collapsed };
    readonly Dictionary<string, string> automaticFailures = new(StringComparer.OrdinalIgnoreCase);
    readonly Image picture = new() { Stretch = Stretch.Uniform };
    readonly TextBlock caption = Ui.Text("", "Small", new Thickness(0, 10, 0, 6));
    readonly WrapPanel captionActions = new();
    readonly TextBlock outputNotice = Ui.Text("", "Small");
    // upscale: scale (2x/3x/4x), TTA and the button
    readonly WrapPanel upscaleBar = new() { Margin = new Thickness(0, 2, 0, 0) };
    readonly List<RadioButton> scales = [];
    readonly ToggleButton ttaChip;
    readonly CheckBox automatic;
    readonly Button upscale;
    int scale = 2;
    readonly WrapPanel thumbs = new();
    readonly DispatcherTimer ticker = new() { Interval = TimeSpan.FromSeconds(1) };
    StoredImage? current;
    List<StoredImage> gallery = [];
    bool busy;
    bool loadingSettings;
    Action? tick;

    /// <summary>The image shown (the one quick edits and batch edits start from).</summary>
    internal StoredImage? Current => current;
    internal string Message => message.Text;
    internal Generation Gen => gen;
    internal BatchQueue Batch { get; }
    internal string Model => Chosen(cloudModel);
    internal string Quality => Chosen(quality);
    internal bool Fake => api.Fake;
    internal bool Simulated => Fake;
    internal string SettingsSummary => $"OpenAI · {ModelName(Model)} · {QualityName(Quality)}";
    /// <summary>The image shown changed.</summary>
    internal event Action? CurrentChanged;
    /// <summary>The provider options changed.</summary>
    internal event Action? SettingsChanged;

    public StudioPanel(Workbench wb, IImageApi api, ImageStore store, PromptPanel promptPanel,
        ImageUpscaling? upscaling = null, Action<ProcessStartInfo>? openShell = null)
    {
        this.wb = wb;
        this.api = api;
        this.store = store;
        this.promptPanel = promptPanel;
        this.openShell = openShell;
        gen = new Generation(api, store, upscaling);
        Batch = new BatchQueue(gen);

        cloudModel = ModelCombo(Pricing.Models);
        quality = Ui.Combo(Pricing.Qualities, o => QualityName((string)o));
        count = Ui.Combo(new object[] { 1, 2, 3, 4 }, o => (int)o == 1 ? "1 imagem" : $"{o} imagens");
        cloudModel.SelectedIndex = 0;
        quality.SelectedIndex = 1;
        count.SelectedIndex = 0;
        AutomationProperties.SetName(cloudModel, "Modelo OpenAI");
        AutomationProperties.SetName(quality, "Qualidade OpenAI");
        var providerRow = Option("Modelo OpenAI", cloudModel);
        qualityCell = Option("Qualidade", quality);
        AutomationProperties.SetName(count, "Quantidade de imagens");
        generationRow = OptionRow(qualityCell, Option("Quantidade", count));
        generationRow.Margin = new Thickness(0, 8, 0, 0);
        providerNote.TextWrapping = TextWrapping.Wrap;
        var options = new StackPanel { Margin = new Thickness(0, 12, 0, 0), Children = { providerRow, generationRow, providerNote } };

        generate = Ui.IconTextButton(Ui.IconSparkle, "Gerar imagem", primary: true, async (_, _) => await Generate(), wrap: true);
        generate.HorizontalAlignment = HorizontalAlignment.Stretch;
        generate.Margin = new Thickness(0, 14, 0, 8);
        batchButton = Ui.IconTextButton(Ui.IconLayers, "Lote", click: (_, _) => ShowBatch());
        batchButton.Margin = new Thickness(8, 14, 0, 8);
        batchButton.ToolTip = "Várias variações de uma vez: expressões, poses, fundos ou roupas";
        var generateRow = new Grid();
        generateRow.ColumnDefinitions.Add(new ColumnDefinition());
        generateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(batchButton, 1);
        generateRow.Children.Add(generate);
        generateRow.Children.Add(batchButton);

        var frame = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = Checker(),
            BorderBrush = Ui.Res<Brush>("Line"),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = picture,
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "Clique duas vezes para abrir em tamanho real"
        };
        frame.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2 && current != null) Open(current.Path); };

        openImage = Ui.IconTextButton(Ui.IconOpen, "Abrir", click: (_, _) => { if (current != null) Open(current.Path); });
        captionActions.Children.Add(openImage);
        captionActions.Children.Add(Ui.IconTextButton(Ui.IconFolder, "Mostrar na pasta", click: (_, _) => ShowInFolder()));
        var outputMenu = new ContextMenu { Background = Ui.Res<Brush>("Surface2"), Foreground = Ui.Res<Brush>("Ink") };
        var chooseOutput = new MenuItem { Header = "Escolher pasta de saída…" };
        chooseOutput.Click += (_, _) => ChooseOutput();
        resetOutput = new MenuItem { Header = "Restaurar pasta padrão" };
        resetOutput.Click += (_, _) => SetOutput(null);
        outputMenu.Items.Add(chooseOutput);
        outputMenu.Items.Add(resetOutput);
        outputButton = Ui.Icon("\uE713", "Pasta de saída", (_, _) => outputMenu.IsOpen = true);
        outputButton.ContextMenu = outputMenu;
        outputMenu.PlacementTarget = outputButton;
        outputMenu.Placement = PlacementMode.Bottom;
        outputButton.IsEnabled = store.Output.CanChange;
        ToolTipService.SetShowOnDisabled(outputButton, true);
        AutomationProperties.SetName(outputButton, "Configurar pasta de saída");
        captionActions.Children.Add(outputButton);
        outputNotice.Foreground = Ui.Res<Brush>("Error");
        AutomationProperties.SetLiveSetting(outputNotice, AutomationLiveSetting.Polite);

        var scaleBar = new StackPanel { Orientation = Orientation.Horizontal };
        var group = "scale-" + Guid.NewGuid().ToString("N");
        foreach (var s in new[] { 2, 3, 4 })
        {
            var r = new RadioButton { Content = $"{s}×", Tag = s, GroupName = group, Style = Ui.Style("Segment"), IsChecked = s == scale };
            r.Checked += (_, _) => { scale = s; UpscaleSettingsChanged(); };
            scales.Add(r);
            scaleBar.Children.Add(r);
        }
        ttaChip = Ui.Chip("TTA");
        ttaChip.Margin = new Thickness(8, 0, 8, 8);
        ttaChip.VerticalAlignment = VerticalAlignment.Center;
        ttaChip.ToolTip = "Mais qualidade: roda o modelo em 8 cópias viradas da imagem e tira a média. Bordas um pouco mais limpas, umas 8 vezes mais lento.";
        ttaChip.Checked += (_, _) => UpscaleSettingsChanged();
        ttaChip.Unchecked += (_, _) => UpscaleSettingsChanged();
        automatic = new CheckBox
        {
            Content = "Automático", Style = Ui.Style("StudioCheckbox"), Foreground = Ui.Res<Brush>("Ink"),
            Margin = new Thickness(0, 0, 8, 8), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Amplia cada nova imagem com a escala e o TTA escolhidos. Mantém o original."
        };
        automatic.Checked += (_, _) => UpscaleSettingsChanged();
        automatic.Unchecked += (_, _) => UpscaleSettingsChanged();
        upscale = Ui.Button("Ampliar", click: async (_, _) => await Upscale());
        upscaleBar.Children.Add(Ui.Text("Ampliar", "Label", new Thickness(0, 0, 10, 8)));
        upscaleBar.Children.Add(new Border { Style = Ui.Style("SegmentBar"), Child = scaleBar, Margin = new Thickness(0, 0, 0, 8) });
        upscaleBar.Children.Add(ttaChip);
        upscaleBar.Children.Add(automatic);
        upscaleBar.Children.Add(upscale);
        upscaleWarning.Foreground = Ui.Res<Brush>("Error");
        showDiagnostic.Style = Ui.Style("Mini");
        showDiagnostic.HorizontalAlignment = HorizontalAlignment.Left;
        showDiagnostic.Click += (_, _) =>
        {
            var open = diagnostic.Visibility != Visibility.Visible;
            diagnostic.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            showDiagnostic.Content = open ? "Ocultar detalhes" : "Ver detalhes";
        };
        upscaleProblem.Children.Add(upscaleWarning);
        upscaleProblem.Children.Add(showDiagnostic);
        upscaleProblem.Children.Add(diagnostic);
        AutomationProperties.SetLiveSetting(upscaleWarning, AutomationLiveSetting.Polite);
        gen.UpscaleFailed += (image, detail) =>
        {
            automaticFailures[image.Path] = detail;
            if (current?.Path == image.Path) ShowUpscaleWarning(detail, automatic: true);
        };

        var thumbsScroll = new ScrollViewer { Content = thumbs, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 8, 0, 0) };

        // the image above, the recent ones below; the line between them drags
        var star = new GridLength(1, GridUnitType.Star);
        var top = Ui.Rows(
            (Ui.Text("Geração de imagens", "H2"), GridLength.Auto), (options, GridLength.Auto), (generateRow, GridLength.Auto), (message, GridLength.Auto),
            (frame, star), (caption, GridLength.Auto), (captionActions, GridLength.Auto), (outputNotice, GridLength.Auto), (upscaleBar, GridLength.Auto),
            (upscaleProblem, GridLength.Auto));
        var bottom = Ui.Rows((Ui.Text("Geradas recentemente", "H2"), GridLength.Auto), (thumbsScroll, star));
        Content = Layout.SplitRows("studioSplit", top, bottom, defaultTop: 0.72, minTop: 410, minBottom: 130);

        promptPanel.ApplyButton.Click += async (_, _) => await ApplyEdit();
        ticker.Tick += (_, _) => tick?.Invoke();
        wb.Changed += RefreshLabels;
        // batch images land in the gallery as they arrive
        store.Saved += ImageSaved;
        store.Output.Changed += OutputChanged;
        Batch.Changed += RefreshBatchButton;

        foreach (var combo in new[] { cloudModel, quality, count })
            combo.SelectionChanged += (_, _) =>
            {
                if (loadingSettings) return;
                Say("");
                RefreshLabels();
                SaveSettings();
                SettingsChanged?.Invoke();
            };
        LoadSettings();
        gen.AutomaticUpscale = automatic.IsChecked == true ? SelectedUpscale() : null;
        LoadGallery();
        RefreshOutput();
        RefreshLabels();
    }

    static ComboBox ModelCombo(IReadOnlyDictionary<string, string> models) =>
        Ui.Combo(models.Cast<object>(), item => ((KeyValuePair<string, string>)item).Value);

    static FrameworkElement Option(string label, UIElement control) => new StackPanel
    {
        Children = { Ui.Text(label, "Label", new Thickness(0, 0, 0, 5)), control }
    };

    static Grid OptionRow(FrameworkElement left, FrameworkElement right)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition());
        left.Margin = new Thickness(0, 0, 5, 0);
        right.Margin = new Thickness(5, 0, 0, 0);
        Grid.SetColumn(right, 1);
        row.Children.Add(left);
        row.Children.Add(right);
        return row;
    }

    static string Chosen(ComboBox c) => c.SelectedItem is ComboBoxItem { Tag: var t } ? t switch
    {
        KeyValuePair<string, string> kv => kv.Key,
        _ => t?.ToString() ?? ""
    } : "";

    string FormatNow => Generation.FormatOf(wb.Sel);

    static string QualityName(string quality) => quality switch
    {
        "medium" => "Média",
        "high" => "Alta",
        "xhigh" => "Muito alta",
        _ => quality
    };

    internal static string ModelName(string model) => Pricing.Models.GetValueOrDefault(model, model);

    internal string? ProviderIssue
        => api.HasKey ? null : $"Configure a variável {OpenAiImages.KeyVariable} para usar a OpenAI.";

    internal string? JobIssue(BatchJob job, bool retry = false)
    {
        if (retry && job.Model is { } previous && !Pricing.Models.ContainsKey(previous))
            return "O modelo anterior não está disponível nesta versão.";
        return ProviderIssue;
    }

    string FormatEstimate(double usd, bool hasImageInput) =>
        "~" + Pricing.Money(usd, Fake) + (hasImageInput ? " + entrada" : "");

    internal string EstimateSuffix(double usd, bool hasImageInput = false) =>
        "  ·  " + FormatEstimate(usd, hasImageInput);

    internal string EstimateSuffix(IReadOnlyCollection<BatchJob> jobs) =>
        jobs.Count == 0 ? "" : EstimateSuffix(jobs.Sum(job => job.Estimate(Quality)), jobs.Any(HasImageInput));

    static bool HasImageInput(BatchJob job) => job.IsEdit || job.Scene?.References.Count > 0;

    internal string JobCostSuffix(BatchJob job)
    {
        if (job.State == JobState.Waiting || job.Model is null)
            return EstimateSuffix(job.Estimate(Quality), HasImageInput(job));
        return "  ·  " + (job.State == JobState.Done ? Pricing.Money(job.Cost, Fake)
            : FormatEstimate(job.Estimate(job.Quality ?? Quality), HasImageInput(job)));
    }

    void RefreshLabels()
    {
        var n = int.Parse(Chosen(count) is { Length: > 0 } s ? s : "1");
        var providerIssue = ProviderIssue;
        var generateIssue = providerIssue;
        providerNote.Text = Fake ? "OpenAI simulada. As imagens são desenhadas pelo app."
                : providerIssue ?? "Os pedidos são enviados à OpenAI.";
        Ui.SetText(generate, (n == 1 ? "Gerar imagem" : $"Gerar {n} imagens") + EstimateSuffix(Pricing.Estimate(Quality, Pricing.Sizes[FormatNow], n)));
        generate.IsEnabled = !busy && generateIssue is null;
        generate.ToolTip = generateIssue;
        var apply = promptPanel.ApplyButton;
        var estimate = EstimateSuffix(Pricing.Estimate(Quality, current?.InputSize ?? Pricing.Sizes[FormatNow], 1));
        promptPanel.ApplyCost.Text = estimate.Length == 0 ? "" : $"Estimativa{estimate} pela imagem ajustada, mais o custo da imagem de entrada.";
        promptPanel.ApplyCost.Visibility = estimate.Length > 0 && apply.Visibility == Visibility.Visible &&
            promptPanel.EditText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var editIssue = providerIssue ?? (current is null ? "Gere ou escolha uma imagem primeiro"
            : null);
        apply.IsEnabled = !busy && editIssue is null;
        apply.ToolTip = editIssue ?? $"Envia {(current?.IsUpscaled == true ? "a imagem original" : "a imagem")} e o ajuste para a OpenAI.";
        ToolTipService.SetShowOnDisabled(generate, true);
        ToolTipService.SetShowOnDisabled(apply, true);
        var tta = ttaChip.IsChecked == true;
        var done = current is null || current.IsUpscaled ? null : store.UpscaledPath(current, scale, tta);
        var name = $"{scale}×" + (tta ? " com TTA" : "");
        Ui.SetText(upscale, done is null ? "Ampliar " + name : "Abrir " + name);
        upscale.IsEnabled = !busy && current is { IsUpscaled: false };
        var size = current is null ? "" : SizeTimes(current.ShownSize, scale);
        upscale.ToolTip = current?.IsUpscaled == true ? "Escolha a imagem original para ampliar."
            : done ?? $"Limpa a transparência e amplia {name}{size} com o Real-ESRGAN no seu PC";
        ToolTipService.SetShowOnDisabled(upscale, true);
        openImage.IsEnabled = current is not null;
    }

    void Say(string text, bool error = false)
    {
        message.Text = text;
        message.Foreground = Ui.Res<Brush>(error ? "Error" : "Muted");
    }

    void ShowUpscaleWarning(string detail, bool automatic = false)
    {
        var failed = detail.Length > 0;
        upscaleProblem.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        var cause = detail.Contains("Vulkan", StringComparison.OrdinalIgnoreCase) ||
            detail.Contains("vkCreateInstance", StringComparison.OrdinalIgnoreCase)
            ? " Verifique o suporte a Vulkan e o driver da GPU."
            : detail.StartsWith("Não achei o Real-ESRGAN", StringComparison.OrdinalIgnoreCase)
                ? " O Real-ESRGAN não foi encontrado." : "";
        var action = automatic ? "A ampliação automática" : "A ampliação";
        upscaleWarning.Text = failed ? $"{action} falhou.{cause} A imagem original foi mantida." : "";
        diagnostic.Text = detail.Replace(" / ", "\n").Trim();
        diagnostic.Visibility = Visibility.Collapsed;
        showDiagnostic.Content = "Ver detalhes";
    }

    UpscaleOptions SelectedUpscale() => new(scale, ttaChip.IsChecked == true);

    void UpscaleSettingsChanged()
    {
        if (loadingSettings) return;
        gen.AutomaticUpscale = automatic.IsChecked == true ? SelectedUpscale() : null;
        RefreshLabels();
        SaveSettings();
    }

    /* ------------------------------------------------------------- actions */

    internal async Task Generate()
    {
        if (!generate.IsEnabled) return;
        var request = Generation.New(wb.Sel.Clone(), wb.PromptText, Model, Quality, int.Parse(Chosen(count)), wb.ManualPrompt is not null);
        await Run("Gerando", request with { Catalog = wb.ActiveCatalog }, gen.CaptureOptions(), wb.CatalogRevision);
    }

    internal async Task ApplyEdit()
    {
        if (busy) return;
        if (current is not { } source) { Say("Gere ou escolha uma imagem primeiro.", error: true); return; }
        if (!promptPanel.ApplyButton.IsEnabled) return;
        // the request as it reads in the quick-edit box, which may have been edited by hand
        var req = promptPanel.EditText;
        if (req.Length == 0) { Say("Nada mudou desde esta imagem: troque alguma opção primeiro.", error: true); return; }
        var options = gen.CaptureOptions();
        var catalog = wb.ActiveCatalog;
        var catalogRevision = wb.CatalogRevision;
        try
        {
            var request = await Generation.EditOf(source, req, wb.Sel.Clone(), Model, Quality);
            await Run("Ajustando", request with { Catalog = catalog }, options, catalogRevision);
        }
        catch (StudioException e) { Say(e.Message, error: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Say("Não deu para ler a imagem: " + e.Message, error: true); }
    }

    async Task Run(string label, ImageRequest request, GenerationOptions options, long catalogRevision)
    {
        ShowUpscaleWarning("");
        busy = true;
        RefreshLabels();
        var started = DateTime.Now;
        tick = () =>
        {
            Say($"{label}… {(int)(DateTime.Now - started).TotalSeconds} s");
        };
        tick();
        ticker.Start();
        try
        {
            var outcome = await gen.Run(request, options); // the gallery reloads as each image is saved
            var activeFolder = OutputFolderSettings.Same(options.Folder, store.Folder);
            if (activeFolder && wb.CatalogRevision == catalogRevision)
            {
                SetCurrent(outcome.Images[0]);
                wb.SetBaseline(request.Selection);
            }
            var many = outcome.Images.Count > 1 ? $" pelas {outcome.Images.Count} imagens" : "";
            var completion = $"Pronto: {Pricing.Money(outcome.Cost, api.Fake)}{many}. Nesta sessão: {Pricing.Money(gen.Spent, api.Fake)}.";
            Say(activeFolder ? completion : completion + $" Arquivos salvos em {options.Folder}.");
        }
        catch (StudioException e) { Say(e.Message, error: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or FormatException or NotSupportedException)
        {
            Say("Não deu para salvar ou ler a imagem: " + e.Message, error: true);
        }
        finally
        {
            ticker.Stop();
            tick = null;
            busy = false;
            RefreshLabels();
        }
    }

    static string SizeTimes(string shown, int scale)
    {
        var parts = shown.Split('×');
        return parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h) ? $" ({w * scale}×{h * scale})" : "";
    }

    // for the --selftest run
    internal Task UpscaleWith(int s, bool tta)
    {
        scales.First(r => (int)r.Tag == s).IsChecked = true;
        ttaChip.IsChecked = tta;
        return Upscale();
    }

    internal async Task Upscale()
    {
        if (busy || current is not { IsUpscaled: false } original) return;
        var options = SelectedUpscale();
        if (store.UpscaledPath(original, options.Scale, options.Tta) is { } existing) { Open(existing); return; }
        busy = true;
        ShowUpscaleWarning("");
        RefreshLabels();
        var name = $"{options.Scale}×" + (options.Tta ? " com TTA" : "");
        var started = DateTime.Now;
        tick = () => Say($"Limpando a transparência e ampliando {name}… {(int)(DateTime.Now - started).TotalSeconds} s");
        tick();
        ticker.Start();
        try
        {
            var dest = await gen.Upscaling.Run(original, options);
            automaticFailures.Remove(original.Path);
            Say($"{name} pronto em {(int)(DateTime.Now - started).TotalSeconds} s: {dest}");
        }
        catch (Exception e) when (ImageUpscaling.CanReport(e))
        {
            Say("");
            if (current?.Path == original.Path) ShowUpscaleWarning(e.Message);
        }
        finally
        {
            ticker.Stop();
            tick = null;
            busy = false;
            RefreshLabels();
        }
    }

    /* ------------------------------------------------------------- gallery */

    void LoadGallery()
    {
        gallery = store.Recent(GalleryLimit);
        thumbs.Children.Clear();
        if (gallery.Count == 0)
        {
            thumbs.Children.Add(Ui.Text("Nenhuma imagem ainda.", "Small"));
            return;
        }
        foreach (var img in gallery)
        {
            var thumb = new Border
            {
                Width = 82,
                Height = 112,
                Margin = new Thickness(0, 0, 8, 8),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Background = Checker(),
                ClipToBounds = true,
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = img,
                ToolTip = img.KindName + " · " + img.ShownSize + (img.NpcCaption is { } npc ? "\nNPC: " + npc : "") + "\nClique para usar: os campos voltam para como ela foi feita",
                Child = new Image { Source = Png.Load(store.ThumbPath(img), 180), Stretch = Stretch.UniformToFill }
            };
            thumb.MouseLeftButtonUp += (_, _) => Pick(img);
            thumbs.Children.Add(thumb);
        }
        MarkCurrent();
    }

    void ImageSaved(StoredImage image)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => ImageSaved(image));
            return;
        }
        if (!OutputFolderSettings.Same(image.OutputRoot, store.Folder)) return;
        LoadGallery();
        RefreshLabels();
    }

    void MarkCurrent()
    {
        foreach (var b in thumbs.Children.OfType<Border>())
            b.BorderBrush = current?.Id == ((StoredImage)b.Tag).Id ? Ui.Res<Brush>("Accent") : Brushes.Transparent;
    }

    internal void Pick(StoredImage img)
    {
        if (busy) return;
        if (img.Selection is JsonNode sel)
        {
            using var doc = JsonDocument.Parse(sel.ToJsonString());
            wb.LoadSelection(Selection.FromJson(doc.RootElement, wb.Engine), img.HandEdited ? img.Prompt : null);
            wb.MarkSent();
        }
        SetCurrent(img);
        Say("Imagem escolhida. Os campos voltaram para como ela foi feita" + (img.HandEdited ? ", e o prompt editado à mão também" : "") + "; mude algo e use o Ajuste rápido.");
    }

    void SetCurrent(StoredImage? img)
    {
        if (current?.Path != img?.Path)
            ShowUpscaleWarning(img is not null && automaticFailures.TryGetValue(img.Path, out var reason) ? reason : "", automatic: true);
        current = img;
        picture.Source = img is null ? null : Png.Load(img.Path);
        caption.Text = img is null ? "" :
            (img.NpcCaption is { } npc ? npc + "  ·  " : "") +
            $"{img.KindName}  ·  {(img.IsUpscaled ? "Real-ESRGAN" : ModelName(img.Model))}  ·  {img.ShownSize}" +
            (img.IsUpscaled ? "" : $"  ·  {QualityName(img.Quality)}" +
                (img.CostUsd is { } cost ? "  ·  " + Pricing.Money(cost, api.Fake) : ""));
        MarkCurrent();
        SaveSettings();
        RefreshLabels();
        CurrentChanged?.Invoke();
    }

    /* --------------------------------------------------------------- batch */

    /// <summary>Opens the batch window (made once; closing it only hides it, so a batch keeps running).</summary>
    internal BatchWindow ShowBatch()
    {
        batchWindow ??= new BatchWindow(Window.GetWindow(this)!, wb, this);
        if (!batchWindow.IsVisible) batchWindow.Show();
        if (batchWindow.WindowState == WindowState.Minimized) batchWindow.WindowState = WindowState.Normal;
        batchWindow.Activate();
        return batchWindow;
    }

    /// <summary>The app is closing: the batch window may close for real.</summary>
    internal void ReleaseBatchWindow() => batchWindow?.AllowClose();

    void RefreshBatchButton()
    {
        var total = Batch.Jobs.Count;
        var done = Batch.Count(JobState.Done);
        var waiting = Batch.Count(JobState.Waiting);
        Ui.SetText(batchButton, Batch.Busy ? $"Lote  {done}/{total}" : waiting > 0 ? $"Lote  ·  {waiting}" : "Lote");
    }

    void Open(string path) => Launch(new ProcessStartInfo(path) { UseShellExecute = true });

    void Launch(ProcessStartInfo start)
    {
        if (openShell is null) Process.Start(start);
        else openShell(start);
    }

    void ShowInFolder()
    {
        try
        {
            if (current is null) Open(store.Folder);
            else Launch(new ProcessStartInfo("explorer.exe", $"/select,\"{current.Path}\""));
        }
        catch (System.ComponentModel.Win32Exception e) { Say("Não foi possível abrir a pasta. " + e.Message, error: true); }
    }

    void ChooseOutput()
    {
        if (!store.Output.CanChange) return;
        var dialog = new OpenFolderDialog { Title = "Escolher pasta de saída", InitialDirectory = store.Folder };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) SetOutput(dialog.FolderName);
    }

    void SetOutput(string? folder)
    {
        try
        {
            store.Output.Set(folder);
            if (store.Output.Notice is null) Say($"Pasta de saída: {store.Folder}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or StudioException)
        { Say("Não foi possível alterar a pasta de saída. " + e.Message, error: true); }
    }

    void OutputChanged()
    {
        if (current is { } image && !OutputFolderSettings.Same(image.OutputRoot, store.Folder))
        {
            SetCurrent(null);
            if (!busy) Say("");
        }
        LoadGallery();
        RefreshOutput();
    }

    void RefreshOutput()
    {
        outputButton.ToolTip = $"Pasta de saída: {store.Folder}" +
            (store.Output.CanChange ? "" : "\nDefinida para esta sessão pela opção --out.");
        resetOutput.IsEnabled = store.Output.Preferred is not null;
        outputNotice.Text = store.Output.Notice ?? "";
        outputNotice.Visibility = outputNotice.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    static DrawingBrush Checker()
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

    /* ------------------------------------------------------------ settings */

    void LoadSettings()
    {
        loadingSettings = true;
        try
        {
            if (!File.Exists(SettingsFile)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(SettingsFile));
            var r = doc.RootElement;
            if (r.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String && Pricing.Models.ContainsKey(m.GetString()!))
                SelectModel(cloudModel, m.GetString());
            if (r.TryGetProperty("quality", out var q) && q.ValueKind == JsonValueKind.String && Pricing.Qualities.Contains(q.GetString()))
                Ui.Select(quality, t => (string?)t == q.GetString());
            if (r.TryGetProperty("scale", out var sc) && sc.TryGetInt32(out var s) && scales.FirstOrDefault(x => (int)x.Tag == s) is { } radio) radio.IsChecked = true;
            if (r.TryGetProperty("tta", out var tt)) ttaChip.IsChecked = tt.ValueKind == JsonValueKind.True;
            if (r.TryGetProperty("automaticUpscale", out var au)) automatic.IsChecked = au.ValueKind == JsonValueKind.True;
            if (r.TryGetProperty("current", out var cur) && ImageStore.GetAt(store.Folder, cur.GetString()) is { } img) SetCurrent(img);
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException) { }
        finally { loadingSettings = false; }
    }

    static void SelectModel(ComboBox combo, string? id) => Ui.Select(combo, item => item is KeyValuePair<string, string> kv && kv.Key == id);

    void SaveSettings()
    {
        if (loadingSettings) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            var json = new JsonObject
            {
                ["model"] = Chosen(cloudModel),
                ["quality"] = Chosen(quality), ["scale"] = scale, ["tta"] = ttaChip.IsChecked == true,
                ["automaticUpscale"] = automatic.IsChecked == true, ["current"] = current?.Id
            };
            // Keep settings owned by other builds that share this profile.
            if (File.Exists(SettingsFile))
            {
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(SettingsFile)) is JsonObject previous)
                        foreach (var (key, value) in previous)
                            if (!json.ContainsKey(key)) json[key] = value?.DeepClone();
                }
                catch (JsonException) { /* Replace invalid settings with the current selections. */ }
            }
            File.WriteAllText(SettingsFile, json.ToJsonString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
