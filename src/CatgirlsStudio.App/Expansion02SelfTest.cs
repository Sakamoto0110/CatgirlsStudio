using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CatgirlsStudio.App.Studio;
using CatgirlsStudio.App.Views;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.App;

/// <summary>Expansion acceptance through the actual WPF controls and fake image pipeline.</summary>
internal static class Expansion02SelfTest
{
    public static async Task Run(MainWindow window, List<string> log)
    {
        const string swimPreset = "exp2-pf-bikini-custom";
        const string board = "exp2-prop-board", paddleboard = "exp2-prop-paddleboard";
        const string topCut = "outfit.full.exp2SwimTopCut";
        const string dressHem = "outfit.dress.exp2EveningHem";
        var wb = window.Bench;
        var sheet = window.Sheet;
        var poses = Walk<ListBox>(window).Single(list => Item(list, swimPreset) is not null);
        OutfitEditor Editor() => Walk<OutfitEditor>(sheet).Single();
        void Mode(string id) => Walk<RadioButton>(Editor()).Single(r => id.Equals(r.Tag)).IsChecked = true;
        void Preset(string id) => poses.SelectedItem = Item(poses, id) ?? throw new InvalidOperationException($"Pose {id} not found");
        ComboBox? OutfitCombo(string id) => Walk<ComboBox>(Editor()).FirstOrDefault(c => Item(c, id) is not null);
        void OutfitOption(string id)
        {
            var combo = OutfitCombo(id) ?? throw new InvalidOperationException($"Outfit option {id} not found");
            combo.SelectedItem = Item(combo, id);
        }
        ToggleButton? Chip(string id) => Walk<ToggleButton>(sheet).FirstOrDefault(b => b.Tag is OptionDef option && option.Id == id);
        void Scene(string id)
        {
            var combo = sheet.ComboFor("background")!;
            combo.SelectedItem = Item(combo, id);
        }
        void Check(string name, bool passed)
        {
            if (!passed) throw new InvalidOperationException($"Expansion 02: {name}");
            log.Add($"expansion 02 -> {name}: pass");
        }

        foreach (var file in new[] { "catalog.json", "outfits.json", "prefabs.json" })
        {
            using var resource = typeof(App).Assembly.GetManifestResourceStream($"CatgirlsStudio.{file}")
                ?? throw new InvalidOperationException($"Missing embedded {file}");
            log.Add($"embedded SHA-256 {file} {Convert.ToHexStringLower(SHA256.HashData(resource))}");
        }

        wb.Reset();
        wb.SaveFavorite("Expansion 02 legacy control");
        wb.SetValue("species", "human");
        wb.ToggleLock("species");
        wb.SetOutfit("outfit.feet", "loafers");
        Mode("dress");
        Preset(swimPreset);
        Check("unlocked preset changes dress to ready", wb.Outfit.Mode(wb.Sel).Id == "ready" &&
            wb.Outfit.PieceIn("full", wb.Sel).Id == "exp2-bikini-builder" && wb.Sel.Values["species"] == "human");
        Check("beach and idle pose controls are reachable", sheet.ComboFor("sceneLighting") is not null &&
            sheet.ComboFor("coastalWeather") is not null && sheet.ComboFor("idlePose") is not null && Chip(board) is not null);
        Check("ready builder offers its own properties and hides covered shoes", OutfitCombo("exp2-bandeau") is not null &&
            OutfitCombo("exp2-high-waist") is not null && OutfitCombo("exp2-ribbed") is not null &&
            OutfitCombo("exp2-cowl") is null && OutfitCombo("loafers") is null && wb.Sel.Values["outfit.feet"] == "loafers");
        OutfitOption("exp2-bandeau");
        OutfitOption("exp2-high-waist");
        OutfitOption("exp2-ribbed");
        Check("builder controls change the composed prompt",
            wb.Sel.Values[topCut] == "exp2-bandeau" && wb.Result.Text.Contains("bandeau") && wb.Result.Text.Contains("ribbed"));
        Click(Chip(board)!);
        Click(Chip(paddleboard)!);
        Check("actual chips replace same-slot props", wb.Sel.Lists["beachProps"].SequenceEqual([paddleboard]) &&
            !Chip(board)!.IsChecked.GetValueOrDefault() && Chip(paddleboard)!.IsChecked.GetValueOrDefault());
        Scene("exp2-pool-infinity");
        Check("pool hides coastal fields and retains raw selection", sheet.ComboFor("sceneLighting") is not null &&
            sheet.ComboFor("coastalWeather") is null && Chip(paddleboard) is null && wb.Sel.Lists["beachProps"].SequenceEqual([paddleboard]));
        Scene("bedroom");
        Check("legacy scene hides all expansion controls", sheet.ComboFor("sceneLighting") is null &&
            sheet.ComboFor("coastalWeather") is null && Chip(paddleboard) is null);
        Scene("exp2-beach-white");
        Check("returning to a beach restores the prop chip", Chip(paddleboard)!.IsChecked.GetValueOrDefault());

        Preset("idle");
        Mode("pieces");
        Preset(swimPreset);
        Check("unlocked preset changes pieces to ready", wb.Outfit.Mode(wb.Sel).Id == "ready");
        Preset("idle");
        Mode("pieces");
        OutfitOption("exp2-fashion-bustier");
        var topRow = LogicalTreeHelper.GetParent(OutfitCombo("exp2-fashion-bustier")!);
        var topCard = LogicalTreeHelper.GetParent(topRow);
        Check("bustier removes the top pattern control", topCard is StackPanel &&
            Walk<ComboBox>(topCard).All(c => Item(c, "polka") is null));
        var outfitLock = Walk<ToggleButton>(Editor()).Single(b => b.ToolTip is string tip && tip.StartsWith("Travar a roupa"));
        Click(outfitLock);
        wb.SetValue("sceneLighting", "exp2-light-golden");
        wb.ToggleLock("sceneLighting");
        Preset(swimPreset);
        Check("locked preset keeps effective mode, garment, identity and lighting", wb.Outfit.Mode(wb.Sel).Id == "pieces" &&
            wb.Outfit.PieceIn("top", wb.Sel).Id == "exp2-fashion-bustier" && wb.Sel.Values["species"] == "human" &&
            wb.Sel.Values["sceneLighting"] == "exp2-light-golden" && !wb.PromptText.Contains("bikini set"));

        Mode("dress");
        OutfitOption("exp2-evening-builder");
        Check("evening builder shows its three controls", OutfitCombo("exp2-velvet") is not null && OutfitCombo("exp2-cowl") is not null &&
            OutfitCombo("exp2-ankle") is not null && OutfitCombo("exp2-bandeau") is null);
        OutfitOption("exp2-velvet");
        OutfitOption("exp2-cowl");
        OutfitOption("exp2-ankle");
        wb.SaveFavorite("Expansion 02 evening builder");
        var restored = new Workbench(wb.Engine);
        Check("state reload preserves locks, hidden choices and builder values",
            restored.Locks.SetEquals(["outfit", "species", "sceneLighting"]) && restored.Sel.Values[dressHem] == "exp2-ankle" &&
            restored.Sel.Values[topCut] == "exp2-bandeau" && restored.Sel.Values["outfit.feet"] == "loafers" &&
            restored.Sel.Lists["beachProps"].SequenceEqual([paddleboard]));
        var favorite = restored.Favorites.Single(f => f.Name == "Expansion 02 evening builder");
        restored.LoadSelection(favorite.Selection);
        Check("new favorite and its effective prompt reload", restored.Sel.Values[dressHem] == "exp2-ankle" &&
            restored.PromptText == wb.PromptText);
        restored.LoadSelection(restored.Favorites.Single(f => f.Name == "Expansion 02 legacy control").Selection);
        Check("legacy favorite reloads in ready mode", restored.Outfit.Mode(restored.Sel).Id == "ready" &&
            restored.Outfit.PieceIn("full", restored.Sel).Id == "cardigan");

        var sent = wb.PromptText;
        await window.Studio.Generate();
        var image = window.Studio.Current ?? throw new InvalidOperationException("Fake generation did not return a gallery image");
        var reopened = new ImageStore(Path.GetDirectoryName(image.Path)!).Get(image.Id)
            ?? throw new InvalidOperationException("Fake image and its sidecar could not be read from disk");
        wb.Reset();
        window.Studio.Pick(reopened);
        Check("fake generation and gallery reload preserve expansion selections", reopened.Prompt == sent &&
            wb.PromptText == sent && wb.Sel.Values[dressHem] == "exp2-ankle" && wb.Sel.Lists["beachProps"].SequenceEqual([paddleboard]));
        wb.Reset();
    }

    static IEnumerable<T> Walk<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T element) yield return element;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var match in Walk<T>(child))
                yield return match;
    }

    static FrameworkElement? Item(ItemsControl control, string id) => control.Items.OfType<FrameworkElement>()
        .FirstOrDefault(e => e.Tag switch
        {
            Prefab prefab => prefab.Id == id,
            Piece piece => piece.Id == id,
            OptionDef option => option.Id == id,
            _ => false
        });

    static void Click(ButtonBase control) => control.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, control));
}
