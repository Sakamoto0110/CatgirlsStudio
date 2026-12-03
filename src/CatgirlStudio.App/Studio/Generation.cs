using System.IO;
using System.Text.Json.Nodes;
using CatgirlStudio.Core;

namespace CatgirlStudio.App.Studio;

/// <summary>Where a batch image came from: its batch, its number there and its label.</summary>
internal sealed record BatchTag(string Id, int Item, string Label);

/// <summary>The NPC an image belongs to, and what it shows of her ("Expressão: Feliz").</summary>
internal sealed record NpcTag(string Id, string Name, string Label);

/// <summary>One request for the Images API: the body to send and what to save with each image.</summary>
internal sealed record ImageRequest(
    string Endpoint, JsonObject Body, string Kind, Selection Selection,
    string? Parent = null, (int W, int H)? Crop = null, bool HandEdited = false, BatchTag? Batch = null, NpcTag? Npc = null,
    SceneComposition? Scene = null, int? Seed = null);

/// <summary>The images a request saved, and what the API reported they cost together.</summary>
internal sealed record ImageOutcome(IReadOnlyList<StoredImage> Images, double? Cost);

/// <summary>Sends requests to the Images API and saves each image with its .json. The studio
/// panel and the batch queue both go through here, so every image is saved the same way.</summary>
internal sealed class Generation(IImageApi api, ImageStore store)
{
    internal const int SceneCapacity = 2;
    public IImageApi Api => api;
    public ImageStore Store => store;

    /// <summary>What the API reported this session, single images and batches together.</summary>
    public double Spent { get; private set; }

    /// <summary>The Formato of a selection, as a key of <see cref="Pricing.Sizes"/>.</summary>
    public static string FormatOf(Selection s) =>
        s.Values.GetValueOrDefault("format") is { } f && Pricing.Sizes.ContainsKey(f) ? f : "portrait";

    /// <summary>New images from a prompt, at the size the selection's Formato asks for.</summary>
    public static ImageRequest New(Selection snap, string prompt, string model, string quality, int n = 1, bool handEdited = false, BatchTag? batch = null, NpcTag? npc = null)
    {
        var fmt = FormatOf(snap);
        var body = new JsonObject
        {
            ["model"] = model,
            ["prompt"] = prompt,
            ["size"] = Pricing.Sizes[fmt],
            ["quality"] = quality,
            ["background"] = snap.Values.GetValueOrDefault("background") == "transparent" ? "transparent" : "opaque",
            ["output_format"] = "png",
            ["n"] = n
        };
        return new ImageRequest("generations", body, "generate", snap, null, Pricing.Crops.TryGetValue(fmt, out var c) ? c : null, handEdited, batch, npc);
    }

    /// <summary>A new image with a saved one attached as the character reference: the prompt
    /// describes a new scene, at the size and background the selection asks for.</summary>
    public static async Task<ImageRequest> FromReference(StoredImage reference, string prompt, Selection snap, string model, string quality, BatchTag? batch = null, NpcTag? npc = null)
    {
        var fmt = FormatOf(snap);
        var body = new JsonObject
        {
            ["model"] = model,
            ["prompt"] = prompt,
            ["size"] = Pricing.Sizes[fmt],
            ["quality"] = quality,
            ["background"] = snap.Values.GetValueOrDefault("background") == "transparent" ? "transparent" : "opaque",
            ["output_format"] = "png",
            ["n"] = 1,
            ["images"] = new JsonArray(new JsonObject { ["image_url"] = "data:image/png;base64," + Convert.ToBase64String(await File.ReadAllBytesAsync(reference.Path)) })
        };
        return new ImageRequest("edits", body, "reference", snap, reference.Id, Pricing.Crops.TryGetValue(fmt, out var c) ? c : null, false, batch, npc);
    }

    /// <summary>An edit of a saved image: the change request ("Edit the last image...") goes with
    /// the image, at its size and background.</summary>
    public static async Task<ImageRequest> EditOf(StoredImage source, string request, Selection snap, string model, string quality, BatchTag? batch = null, NpcTag? npc = null)
    {
        const string Lead = "Edit the last image.";
        var prompt = request.StartsWith(Lead) ? "Edit this image." + request[Lead.Length..] : request;
        var body = new JsonObject
        {
            ["model"] = model,
            ["prompt"] = prompt,
            ["size"] = source.Size,
            ["quality"] = quality,
            ["background"] = source.Background,
            ["output_format"] = "png",
            ["n"] = 1,
            ["images"] = new JsonArray(new JsonObject { ["image_url"] = "data:image/png;base64," + Convert.ToBase64String(await File.ReadAllBytesAsync(source.Path)) })
        };
        return new ImageRequest("edits", body, "edit", snap, source.Id, source.Crop, false, batch, npc);
    }

    /// <summary>Sends the request and saves every image it returns (wallpapers cropped to the
    /// screen size). API errors the user can act on come as <see cref="StudioException"/>.</summary>
    public async Task<ImageOutcome> Run(ImageRequest r, CancellationToken ct = default)
    {
        if (r.Scene is { } scene && SceneLimit(scene) is { } issue) throw new StudioException(issue);
        var result = await api.PostAsync(r.Endpoint, r.Body, ct);
        var total = Pricing.CostOf(result.Usage);
        var each = total is { } t ? Math.Round(t / result.Images.Count, 5) : (double?)null;
        Spent += total ?? 0;
        var saved = new List<StoredImage>();
        foreach (var png in result.Images)
        {
            var meta = new JsonObject
            {
                ["kind"] = r.Kind,
                ["created"] = DateTime.Now.ToString("s"),
                ["model"] = r.Body["model"]!.GetValue<string>(),
                ["quality"] = r.Body["quality"]!.GetValue<string>(),
                ["size"] = r.Body["size"]!.GetValue<string>(),
                ["background"] = r.Body["background"]!.GetValue<string>(),
                ["prompt"] = r.Body["prompt"]!.GetValue<string>(),
                ["handEdited"] = r.HandEdited ? true : null, // the prompt was typed by hand, not built from the selection
                ["selection"] = r.Selection.ToJson(),
                ["parent"] = r.Parent,
                ["costUsd"] = each,
                ["usage"] = result.Usage?.DeepClone(),
                ["requestId"] = result.RequestId,
                ["crop"] = r.Crop is { } c ? new JsonArray(c.W, c.H) : null,
                ["batch"] = r.Batch is { } b ? new JsonObject { ["id"] = b.Id, ["item"] = b.Item, ["label"] = b.Label } : null,
                ["npc"] = r.Npc is { } npc ? new JsonObject { ["id"] = npc.Id, ["name"] = npc.Name, ["label"] = npc.Label } : null
            };
            if (r.Scene is { } sceneSnap) meta["sceneDraft"] = JsonNode.Parse(sceneSnap.Document);
            if (r.Seed is { } seed) meta["seed"] = seed;
            var bytes = r.Crop is { } size ? Png.CenterCrop(png, size.W, size.H) : png;
            saved.Add(store.Save(bytes, meta, r.Selection.PrefabId));
        }
        return new ImageOutcome(saved, total);
    }

    internal static string? SceneLimit(SceneComposition snapshot)
    {
        var count = SceneDraft.Parse(snapshot.Document).ActiveCharacterIds.Count;
        if (count > SceneCapacity) return "A geração aceita até duas personagens ativas.";
        if (!snapshot.Valid) return "Corrija os erros da cena antes de gerar.";
        if (snapshot.References.Count > 1 || (snapshot.References.Count == 1 && count != 1))
            return "O fornecedor só aceita referência de identidade para uma única personagem ativa.";
        return null;
    }

    internal async Task<ImageRequest> ForScene(BatchJob job, BatchTag batch)
    {
        var snapshot = job.Scene!;
        if (SceneLimit(snapshot) is { } issue) throw new StudioException(issue);
        var request = New(job.Selection, snapshot.Text, job.Model!, job.Quality!, batch: batch);
        if (snapshot.References.SingleOrDefault() is { } link)
        {
            var image = store.Get(link.Asset) ?? throw new StudioException("A imagem de referência não está na biblioteca experimental.");
            request = await FromReference(image, "Use the attached image as the identity reference for Participant 1.\n\n" +
                snapshot.Text, job.Selection, job.Model!, job.Quality!, batch);
        }
        return request with { Scene = snapshot, Seed = job.Seed };
    }
}
