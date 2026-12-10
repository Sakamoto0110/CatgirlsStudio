using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CatgirlStudio.App.Studio;
using CatgirlStudio.App.Theme;
using CatgirlStudio.App.Views;
using CatgirlStudio.Core;

namespace CatgirlStudio.App;

/// <summary>The workbench: poses, character sheet, prompt, and image generation.</summary>
internal sealed partial class MainWindow : Window
{
    readonly Workbench wb;

    // for the --selftest run
    internal Workbench Bench => wb;
    internal StudioPanel Studio { get; }
    internal CharacterSheet Sheet { get; }
    internal PromptPanel Prompt { get; }
    internal ComboBox CatalogPicker { get; }
    internal Task CatalogSwitchCompletion { get; private set; } = Task.CompletedTask;
    /// <summary>The saved NPCs, and the queue their sets are made in.</summary>
    internal NpcBook Npcs { get; }
    internal BatchQueue NpcQueue { get; }
    NpcWindow? npcWindow;
    SceneWindow? sceneWindow;
    readonly SceneComposer scenes;
    readonly StudioWeightedSelection weighted;

    public MainWindow(Workbench wb, IImageApi api, ImageStore store, SceneComposer scenes,
        StudioWeightedSelection weighted, WorkbenchCatalogs? catalogs = null)
    {
        this.wb = wb;
        this.scenes = scenes;
        this.weighted = weighted;
        Title = "Catgirl Studio 2.5 · experimental";
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(1760, workArea.Width);
        Height = Math.Min(1000, workArea.Height);
        MinWidth = Math.Min(960, workArea.Width);
        MinHeight = Math.Min(540, workArea.Height);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.Res<Brush>("Bg");
        Foreground = Ui.Res<Brush>("Ink");
        FontFamily = Ui.Res<FontFamily>("UiFont");
        FontSize = 13;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Resources/neko-purple-light.ico"));

        var top = new DockPanel { Margin = new Thickness(26, 18, 26, 14), LastChildFill = false };
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Resources/neko-purple-light.ico")), Width = 30, Height = 30, Margin = new Thickness(0, 0, 12, 0) });
        brand.Children.Add(new StackPanel
        {
            Children =
            {
                Ui.Text("Catgirl Studio", "Title"),
                Ui.Text("monte a personagem, gere e ajuste a imagem", "Small")
            }
        });
        DockPanel.SetDock(brand, Dock.Left);
        top.Children.Add(brand);
        var actions = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var npcs = Ui.IconTextButton(Ui.IconPeople, "NPCs");
        npcs.IsEnabled = false;
        npcs.ToolTip = "Personagens fixas: retrato de referência, expressões, roupas e cenas com o mesmo rosto";
        actions.Children.Add(npcs);
        var sceneShortcut = Ui.Button("Cenas 2.5");
        sceneShortcut.IsEnabled = false;
        actions.Children.Add(sceneShortcut);
        var weightStatus = Ui.Text("");
        var rollFields = Ui.IconTextButton(Ui.IconDice, "Sortear campos");
        var rollPose = Ui.Button("Pose aleatória");
        bool rolling = false;
        bool closeAfterRoll = false;
        bool syncingCatalogPicker = false;
        CancellationTokenSource? catalogSwitch = null;
        string? pendingCatalog = null;
        string? catalogError = null;
        async Task Roll(bool pose)
        {
            if (rolling) return;
            rolling = true;
            var catalogRevision = wb.CatalogRevision;
            rollFields.IsEnabled = rollPose.IsEnabled = false;
            RefreshRollSettings();
            string? feedback = null;
            try
            {
                if (!await wb.RollFromToolbar(pose))
                    feedback = "Sorteio descartado porque a ficha mudou.";
            }
            catch (Exception ex) { feedback = "Falha no sorteio: " + ex.Message; }
            finally
            {
                rolling = false;
                rollFields.IsEnabled = rollPose.IsEnabled = true;
                RefreshRollSettings();
                if (feedback is not null && wb.CatalogRevision == catalogRevision &&
                    pendingCatalog is null && catalogError is null)
                    weightStatus.ToolTip = weightStatus.Text = feedback;
                if (closeAfterRoll)
                {
                    closeAfterRoll = false;
                    _ = Dispatcher.BeginInvoke(Close);
                }
            }
        }
        DockPanel.SetDock(actions, Dock.Right);
        top.Children.Add(actions);

        var rollSettings = new DockPanel { Margin = new Thickness(26, 0, 26, 8), LastChildFill = true };
        CatalogPicker = Ui.Combo(WorkbenchCatalogs.Versions.Cast<object>(), item => $"v{item}");
        CatalogPicker.MinWidth = 72;
        CatalogPicker.Margin = new Thickness(6, 0, 12, 0);
        CatalogPicker.IsEnabled = catalogs is not null;
        CatalogPicker.ToolTip = "Troca o catálogo da ficha durante esta sessão.";
        AutomationProperties.SetName(CatalogPicker, "Catálogo");
        var catalogLabel = Ui.Text("Catálogo", "Small");
        catalogLabel.VerticalAlignment = VerticalAlignment.Center;
        var useWeights = Ui.Chip("Usar pesos v4");
        useWeights.Margin = new Thickness(0);
        var temperatures = new Dictionary<string, string>
            { ["low"] = "Baixa", ["normal"] = "Normal", ["high"] = "Alta", ["chaos"] = "Caos" };
        var temperature = Ui.Combo(temperatures.Cast<object>(), option => ((KeyValuePair<string, string>)option).Value);
        temperature.MinWidth = 92;
        temperature.Margin = new Thickness(6, 0, 12, 0);
        temperature.ToolTip = "Temperatura do sorteio com pesos. Caos dá a mesma chance às opções elegíveis.";
        AutomationProperties.SetName(temperature, "Temperatura do sorteio com pesos");
        temperature.SelectionChanged += (_, _) =>
        {
            if (temperature.SelectedItem is ComboBoxItem { Tag: KeyValuePair<string, string> value })
                wb.WeightTemperature = value.Key;
        };
        weightStatus.VerticalAlignment = VerticalAlignment.Center;
        weightStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetLiveSetting(weightStatus, AutomationLiveSetting.Polite);
        foreach (var control in new FrameworkElement[] { catalogLabel, CatalogPicker, useWeights, temperature })
        {
            DockPanel.SetDock(control, Dock.Left);
            rollSettings.Children.Add(control);
        }
        rollSettings.Children.Add(weightStatus);
        void RefreshRollSettings()
        {
            useWeights.IsEnabled = wb.HasGraphWeights;
            useWeights.IsChecked = wb.UseGraphWeights;
            useWeights.ToolTip = wb.HasGraphWeights
                ? "Usa as preferências v4 do grafo ao sortear campos e poses desta bancada."
                : "Pesos v4 indisponíveis · incompatíveis com este catálogo.";
            ToolTipService.SetShowOnDisabled(useWeights, true);
            temperature.IsEnabled = wb.UseGraphWeights;
            Ui.Select(temperature, item => item is KeyValuePair<string, string> value && value.Key == wb.WeightTemperature);
            weightStatus.Text = catalogError ?? (pendingCatalog is not null ? $"Carregando catálogo v{pendingCatalog}…" :
                rolling ? "Sorteando…" :
                !wb.HasGraphWeights ? "Pesos v4 indisponíveis · incompatíveis com este catálogo" :
                wb.WeightStatus.Length > 0 ? wb.WeightStatus : wb.UseGraphWeights ? "Pesos v4 ativos" : "Sorteio padrão");
            weightStatus.ToolTip = weightStatus.Text;
        }
        useWeights.Click += (_, _) =>
        {
            wb.UseGraphWeights = useWeights.IsChecked == true;
            RefreshRollSettings();
        };
        wb.Changed += RefreshRollSettings;
        RefreshRollSettings();
        rollFields.Click += async (_, _) => await Roll(false);
        rollPose.Click += async (_, _) => await Roll(true);
        actions.Children.Add(rollFields);
        actions.Children.Add(rollPose);
        actions.Children.Add(Ui.Button("Restaurar padrão", click: (_, _) => Reset()));

        var prompt = Prompt = new PromptPanel(wb);
        Studio = new StudioPanel(wb, api, store, prompt);
        Ui.Select(CatalogPicker, item => Equals(item, wb.CatalogVersion));
        CatalogPicker.SelectionChanged += (_, _) =>
        {
            if (syncingCatalogPicker || catalogs is null ||
                CatalogPicker.SelectedItem is not ComboBoxItem { Tag: string version }) return;
            CatalogSwitchCompletion = ChangeCatalog(version, catalogs);
        };
        async Task ChangeCatalog(string version, WorkbenchCatalogs available)
        {
            CancelCatalogSwitch();
            catalogError = null;
            if (version == wb.CatalogVersion)
            {
                RefreshRollSettings();
                return;
            }

            using var request = new CancellationTokenSource();
            catalogSwitch = request;
            pendingCatalog = version;
            RefreshRollSettings();
            try
            {
                var target = await available.LoadAsync(version, request.Token);
                var replacedPrompt = await wb.SwitchCatalogAsync(target, request.Token);
                if (replacedPrompt) prompt.Say("O novo catálogo gerou um prompt a partir da ficha.");
            }
            catch (Exception error)
            {
                if (request.IsCancellationRequested) return;
                syncingCatalogPicker = true;
                try { Ui.Select(CatalogPicker, item => Equals(item, wb.CatalogVersion)); }
                finally { syncingCatalogPicker = false; }
                catalogError = $"Falha ao carregar o catálogo v{version}. {error.Message}";
                prompt.Say("A ficha anterior foi mantida.");
            }
            finally
            {
                if (ReferenceEquals(catalogSwitch, request))
                {
                    catalogSwitch = null;
                    pendingCatalog = null;
                    RefreshRollSettings();
                }
            }
        }
        void CancelCatalogSwitch()
        {
            var previous = catalogSwitch;
            catalogSwitch = null;
            pendingCatalog = null;
            previous?.Cancel();
        }
        Closed += (_, _) =>
        {
            CancelCatalogSwitch();
            Studio.Gen.Upscaling.Stop();
        };
        Npcs = new NpcBook(wb.Engine);
        NpcQueue = new BatchQueue(Studio.Gen);

        Sheet = new CharacterSheet(wb);
        var columns = new WorkbenchColumns(Ui.Card(new PoseShelf(wb)), Ui.Card(Sheet), Ui.Card(prompt), Ui.Card(Studio))
            { Margin = new Thickness(26, 6, 26, 26) };
        prompt.CollapseButton.Click += (_, _) => columns.TogglePrompt();

        var root = new DockPanel { Background = Ui.Res<Brush>("Bg") };
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        DockPanel.SetDock(rollSettings, Dock.Top);
        root.Children.Add(rollSettings);
        root.Children.Add(columns);
        var scale = new ScaleTransform();
        root.LayoutTransform = scale;
        var viewport = new Border { Child = root, ClipToBounds = true };
        viewport.SizeChanged += (_, e) =>
        {
            // WPF supplies the client area in DIPs at the current monitor's DPI.
            double density = Math.Clamp(Math.Min((e.NewSize.Width - 1000) / 700, (e.NewSize.Height - 560) / 370), 0, 1);
            density = Math.Round(density * 20) / 20;
            scale.ScaleX = scale.ScaleY = .90 + .10 * density;
            double side = 14 + 12 * density;
            top.Margin = new Thickness(side, 10 + 8 * density, side, 8 + 6 * density);
            rollSettings.Margin = new Thickness(side, 0, side, 5 + 3 * density);
            columns.Margin = new Thickness(side, 4 + 2 * density, side, side);
            columns.SetDensity(density);
        };
        Content = viewport;
        SourceInitialized += (_, _) =>
        {
            ThemeColors.DarkTitleBar(this);
            FitMonitorWorkArea(VisualTreeHelper.GetDpi(this));
        };
        DpiChanged += (_, e) => FitMonitorWorkArea(e.NewDpi);
        Closing += (_, e) =>
        {
            if (rolling)
            {
                closeAfterRoll = true;
                e.Cancel = true;
                return;
            }
            var pending = new[] { Studio.Batch, NpcQueue, sceneWindow?.Queue }.OfType<BatchQueue>()
                .SelectMany(queue => queue.Jobs).Where(job => job.State is JobState.Queued or JobState.Running).ToList();
            var cloudNotice = !Studio.Fake && pending.Any(job => job.Model is { } model && !LocalGeneration.IsLocal(model))
                ? " Pedidos já aceitos pela OpenAI podem ser cobrados." : "";
            if (pending.Count > 0 && MessageBox.Show(this,
                    $"Ainda há {pending.Count} imagem(ns) gerando ou na fila. Fechar agora interrompe o processamento." + cloudNotice,
                    "Fechar o Catgirl Studio", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            {
                e.Cancel = true;
                return;
            }
            Studio.ReleaseBatchWindow();
            npcWindow?.AllowClose();
        };
    }

    void FitMonitorWorkArea(DpiScale dpi)
    {
        var monitor = MonitorFromWindow(new WindowInteropHelper(this).Handle, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || GetMonitorInfo(monitor, ref info) == 0) return;
        double width = (info.Work.Right - info.Work.Left) / dpi.DpiScaleX;
        double height = (info.Work.Bottom - info.Work.Top) / dpi.DpiScaleY;
        MinWidth = Math.Min(960, width);
        MinHeight = Math.Min(540, height);
        if (WindowState != WindowState.Normal) return;
        Width = Math.Min(Width, width);
        Height = Math.Min(Height, height);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public MonitorRect Monitor, Work; public uint Flags; }

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static partial int GetMonitorInfo(nint monitor, ref MonitorInfo info);

    internal SceneWindow ShowScenes()
    {
        if (sceneWindow is null)
        {
            sceneWindow = new SceneWindow(this, scenes, Studio.Gen, weighted, Studio);
            sceneWindow.Closed += (_, _) => sceneWindow = null;
        }
        if (!sceneWindow.IsVisible) sceneWindow.Show();
        if (sceneWindow.WindowState == WindowState.Minimized) sceneWindow.WindowState = WindowState.Normal;
        sceneWindow.Activate();
        return sceneWindow;
    }

    /// <summary>Opens the NPC window (made once; closing it only hides it, so images keep coming in).</summary>
    internal NpcWindow ShowNpcs()
    {
        npcWindow ??= new NpcWindow(this, wb, Studio, Npcs, NpcQueue);
        if (!npcWindow.IsVisible) npcWindow.Show();
        if (npcWindow.WindowState == WindowState.Minimized) npcWindow.WindowState = WindowState.Normal;
        npcWindow.Activate();
        return npcWindow;
    }

    void Reset()
    {
        if (MessageBox.Show(this, "Voltar todos os campos ao padrão e destravar tudo?", "Restaurar padrão", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            wb.Reset();
    }
}
