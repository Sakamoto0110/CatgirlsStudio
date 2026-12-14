using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.App.Studio;

/// <summary>
/// An NPC's set: the neutral reference portrait, then variants made from it. An expression or
/// an outfit is a targeted edit of the reference (only that changes, so the face stays); a new
/// pose is a new scene with the reference attached as the character reference. Each image is
/// tagged with the NPC and goes into her set to be reviewed against the reference.
/// </summary>
internal static partial class NpcSet
{
    public const string Portrait = "portrait";

    /// <summary>How the reference portrait is framed (camera options).</summary>
    public static readonly (string Id, string Name)[] Framings = [("knees", "Joelhos para cima"), ("full", "Corpo inteiro"), ("portrait", "Busto")];

    /// <summary>What the set can vary, and how each is made.</summary>
    public static readonly (string Id, string Name)[] Axes = [(Variants.Expression, "Expressões"), (Variants.Outfit, "Roupas"), (Variants.Pose, "Cenas")];

    public static string FramingName(string id) => Framings.FirstOrDefault(f => f.Id == id).Name ?? id;

    public static string AxisName(string axis) => axis switch
    {
        Portrait => "Retrato",
        Variants.Expression => "Expressão",
        Variants.Outfit => "Roupa",
        Variants.Pose => "Cena",
        _ => axis
    };

    public static string MethodName(string method) => method switch
    {
        NpcImage.Edit => "Ajuste da referência",
        NpcImage.Reference => "Cena nova com a referência",
        _ => "Prompt próprio"
    };

    static NpcTag Tag(Npc npc, string axis, string label) => new(npc.Id, npc.Name, AxisName(axis) + ": " + label);

    /// <summary>The neutral portrait every variant starts from, as a new image.</summary>
    public static BatchJob PortraitJob(Workbench wb, Npc npc, string framing, bool opaque = false)
    {
        var sel = Character.Portrait(wb.Engine, npc.Look, framing);
        if (opaque) sel = wb.SelectionRules.SetValue(sel, "background", "white");
        const string label = "Retrato neutro";
        return new BatchJob
        {
            Axis = Portrait, Kind = "Retrato · " + FramingName(framing).ToLowerInvariant(), Label = label, Selection = sel,
            Prompt = wb.Engine.Build(sel).Text, Npc = Tag(npc, Portrait, label), OptionId = framing
        };
    }

    /// <summary>The values an axis offers. Outfits are the ready outfits her style allows.</summary>
    public static IReadOnlyList<VariantOption> Options(Workbench wb, Selection setup, string axis) =>
        StudioNpcBridge.For(wb.Catalog).Options(setup, axis, npc: true)
            .Select(id => Variants.Label(wb, axis, id)).ToArray();

    /// <summary>The value the setup already has on an axis (an edit to it would change nothing).</summary>
    public static string? CurrentId(Workbench wb, Selection setup, string axis) =>
        StudioNpcBridge.For(wb.Catalog).Current(setup, axis, npc: true);

    /// <summary>The fields the reference was made with; null when it was saved without them.</summary>
    public static Selection? ReferenceSetup(Workbench wb, StoredImage reference) => Variants.SourceSelection(wb, reference);

    /// <summary>The lead of a "new scene with the reference" prompt, for the setup's species.</summary>
    public static string Lead(Workbench wb, Selection s) =>
        wb.Catalog.Blocks.TryGetValue("referenceLead", out var lead) ? PromptEngine.Tidy(wb.Engine.Expand(lead, s, null)) : "";

    /// <summary>A job per picked value, all starting from the reference. Values the reference
    /// already shows are left out (as an edit they would change nothing).</summary>
    public static VariantPlan Plan(Workbench wb, Npc npc, StoredImage reference, string axis, IEnumerable<string> picked)
    {
        if (ReferenceSetup(wb, reference) is not { } from) return new VariantPlan([], 0);
        var jobs = new List<BatchJob>();
        var skipped = 0;
        foreach (var step in StudioNpcBridge.For(wb.Catalog).Plan(from, axis, picked, npc: true))
        {
            var opt = Variants.Label(wb, axis, step.Id);
            var target = step.Selection;
            if (step.Method == NpcImage.Reference)
            {
                jobs.Add(new BatchJob
                {
                    Axis = axis, Kind = "Cena · com referência", Label = opt.Label, Selection = target,
                    Prompt = Lead(wb, target) + "\n\n" + wb.Engine.Build(target).Text,
                    Source = reference, UsesReference = true, Npc = Tag(npc, axis, opt.Label), OptionId = opt.Id
                });
                continue;
            }
            var request = wb.Engine.EditRequest(from, target);
            if (request.Text.Length == 0) { skipped++; continue; }
            jobs.Add(new BatchJob
            {
                Axis = axis, Kind = AxisName(axis) + " · ajuste", Label = opt.Label, Selection = target,
                Prompt = request.Text, Source = reference, Npc = Tag(npc, axis, opt.Label), OptionId = opt.Id
            });
        }
        return new VariantPlan(jobs, skipped);
    }

    /// <summary>The finished job as an image of the set, waiting for review.</summary>
    public static NpcImage Record(BatchJob job) => new()
    {
        ImageId = job.Image!.Id,
        Axis = job.Axis,
        OptionId = job.OptionId,
        Label = job.Label,
        Method = job.UsesReference ? NpcImage.Reference : job.IsEdit ? NpcImage.Edit : NpcImage.New
    };

    /// <summary>Overlap below which a targeted edit's outline counts as changed: an expression
    /// should leave it alone; an outfit may change it a little (a skirt, sleeves).</summary>
    public const double ExpressionOverlap = 0.88, OutfitOverlap = 0.72;
    /// <summary>How much the figure's height may change in an expression edit.</summary>
    public const double HeightTolerance = 0.05;

    /// <summary>
    /// The app's own look at a targeted edit, which keeps the pose and framing: on a transparent
    /// background the outline should match the reference's. Suggests the drift it sees (the
    /// review still decides). A scene with the reference has its own pose, so it is not checked.
    /// </summary>
    public static void Check(NpcImage record, StoredImage reference, StoredImage image)
    {
        if (record.Method != NpcImage.Edit) return;
        try
        {
            var a = Png.Read(reference.Path);
            var b = Png.Read(image.Path);
            var ma = ImageOps.Silhouette(a.Bgra, a.Width, a.Height);
            var mb = ImageOps.Silhouette(b.Bgra, b.Width, b.Height);
            if (ma is null || mb is null || ImageOps.CompareSilhouettes(ma, mb) is not { } c) return;
            record.Overlap = c.Overlap;
            var drift = Drift.None;
            if (c.Overlap < (record.Axis == Variants.Outfit ? OutfitOverlap : ExpressionOverlap)) drift |= Drift.Silhouette;
            if (record.Axis == Variants.Expression && Math.Abs(c.Height - 1) > HeightTolerance) drift |= Drift.Proportions;
            record.Suggested = drift;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or ArgumentException or UnauthorizedAccessException)
        {
            // no check for an image that cannot be read; the review still works
        }
    }

    /// <summary>
    /// Copies the approved images to npcs\&lt;name&gt; in the image folder, named by what they show
    /// ("02-expressao-feliz.png"), with npc.json describing her and the set. Returns the folder.
    /// </summary>
    public static string Export(Npc npc, ImageStore store)
    {
        var folder = Path.Combine(store.Folder, "npcs", Slug(npc.Name) is { Length: > 0 } s ? s : npc.Id);
        Directory.CreateDirectory(folder);
        // the set as it is now: images exported before and no longer approved go away
        foreach (var old in Directory.EnumerateFiles(folder, "*.png")) File.Delete(old);
        var items = new JsonArray();
        var n = 0;
        // the reference first, then the rest in the order they were made
        foreach (var img in npc.Images.Where(i => i.Review == Review.Approved).OrderBy(i => i.ImageId == npc.ReferenceId ? 0 : 1).ThenBy(i => i.At))
        {
            if (store.Get(img.ImageId) is not { } stored) continue;
            // "02-expressao-feliz-rindo", "01-retrato-neutro" (no "retrato-retrato")
            var (what, label) = (Slug(AxisName(img.Axis)), Slug(img.Label));
            var file = $"{++n:00}-" + (label.StartsWith(what) ? label : $"{what}-{label}") + ".png";
            File.Copy(stored.Path, Path.Combine(folder, file), overwrite: true);
            items.Add(new JsonObject
            {
                ["file"] = file, ["axis"] = img.Axis, ["option"] = img.OptionId, ["label"] = img.Label,
                ["method"] = img.Method, ["image"] = img.ImageId, ["reference"] = img.ImageId == npc.ReferenceId ? true : null
            });
        }
        var about = new JsonObject
        {
            ["id"] = npc.Id, ["name"] = npc.Name, ["role"] = npc.Role, ["personality"] = npc.Personality,
            ["exported"] = DateTimeOffset.Now.ToString("o"), ["images"] = items
        };
        File.WriteAllText(Path.Combine(folder, "npc.json"), about.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        return folder;
    }

    [GeneratedRegex(@"[^a-z0-9]+")] private static partial Regex NotWord();

    /// <summary>"Expressão: Feliz, rindo" -> "expressao-feliz-rindo".</summary>
    public static string Slug(string text)
    {
        var plain = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(char.ToLowerInvariant(c));
        var slug = NotWord().Replace(plain.ToString(), "-").Trim('-');
        return slug.Length > 40 ? slug[..40].TrimEnd('-') : slug;
    }
}
