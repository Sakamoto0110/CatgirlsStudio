using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CatgirlStudio.Core;

namespace CatgirlStudio.App.Studio;

/// <summary>Build an API-format graph using only nodes bundled with ComfyUI.</summary>
internal static class LocalWorkflow
{
    /// <summary>The prompt engine whose fields feed the model adapters; set once at startup.</summary>
    internal static PromptEngine? Engine { get; private set; }

    internal static void Configure(PromptEngine engine) => Engine = engine;

    internal static JsonObject Build(JsonElement model, ImageRequest request, string? input, ulong seed, out JsonObject receipt)
    {
        string key = model.GetProperty("key").GetString()!;
        var settings = model.GetProperty("settings");
        var body = request.Body;
        var text = body["prompt"]!.GetValue<string>();
        var count = request.Scene is null ? 1 : SceneDraft.Parse(request.Scene.Document).ActiveCharacterIds.Count;
        // A generated, referenced or edited image describes its whole selection field by field; an edit's
        // "change only..." text means nothing to a diffusion model, which redraws the target from the input.
        var fields = request.Scene is null && !request.HandEdited
            ? (request.Catalog?.Engine ?? Engine)?.Fields(request.Selection) : null;
        var adapted = PromptAdapters.Select(PromptImageProvider.ComfyUi, key)(
            new PromptAdapterInput(text, request.HandEdited ? text : null, count, Fields: fields));
        var (positive, negative) = (adapted.Positive, adapted.Negative ?? "");
        var chunks = adapted.Chunks is { Count: > 0 } c ? c : [positive];
        var size = body["size"]!.GetValue<string>().Split('x');
        int w = int.Parse(size[0]), h = int.Parse(size[1]);
        if (w is < 64 or > 4096 || h is < 64 or > 4096) throw new StudioException("Tamanho local inválido.");
        var ratio = Math.Min(1, Math.Sqrt((double)settings.GetProperty("width").GetInt32() *
            settings.GetProperty("height").GetInt32() / (w * h)));
        int width = Math.Max(64, (int)Math.Round(w * ratio / 8) * 8);
        int height = Math.Max(64, (int)Math.Round(h * ratio / 8) * 8);
        var graph = new JsonObject();
        void Add(string id, string type, object inputs) =>
            graph[id] = JsonSerializer.SerializeToNode(new { class_type = type, inputs });
        object[] Link(string node, int slot = 0) => [node, slot];
        Add("1", "CheckpointLoaderSimple", new { ckpt_name = model.GetProperty("file") });
        var clip = Link("1", 1);
        if (model.GetProperty("clip_skip") is { ValueKind: JsonValueKind.Number } skip)
        {
            Add("2", "CLIPSetLastLayer", new { clip, stop_at_clip_layer = -skip.GetInt32() });
            clip = Link("2");
        }
        var vae = Link("1", 2);
        if (model.GetProperty("vae").GetString() is string file)
        {
            Add("8", "VAELoader", new { vae_name = file });
            vae = Link("8");
        }
        // each chunk gets its own CLIP window; ConditioningConcat joins them in order
        Add("3", "CLIPTextEncode", new { text = chunks[0], clip });
        var conditioning = Link("3");
        for (var i = 1; i < chunks.Count; i++)
        {
            Add($"2{i}", "CLIPTextEncode", new { text = chunks[i], clip });
            Add($"3{i}", "ConditioningConcat", new { conditioning_to = conditioning, conditioning_from = Link($"2{i}") });
            conditioning = Link($"3{i}");
        }
        Add("4", "CLIPTextEncode", new { text = negative, clip });
        var latent = Link("5");
        if (input is null)
            Add("5", "EmptyLatentImage", new { width, height, batch_size = 1 });
        else
        {
            Add("5", "LoadImage", new { image = input });
            Add("11", "ImageScale", new { image = Link("5"), upscale_method = "lanczos", width, height, crop = "center" });
            Add("6", "VAEEncode", new { pixels = Link("11"), vae });
            latent = Link("6");
        }
        var denoise = input is null ? 1.0 : 0.72;
        Add("7", "KSampler", new
        {
            seed, steps = settings.GetProperty("steps"), cfg = settings.GetProperty("cfg"),
            sampler_name = settings.GetProperty("sampler"), scheduler = settings.GetProperty("scheduler"),
            denoise, model = Link("1"), positive = conditioning, negative = Link("4"), latent_image = latent
        });
        Add("9", "VAEDecode", new { samples = Link("7"), vae });
        var images = Link("9");
        if (width != w || height != h)
        {
            Add("12", "ImageScale", new { image = images, upscale_method = "lanczos", width = w, height = h, crop = "center" });
            images = Link("12");
        }
        Add("10", "PreviewImage", new { images });
        receipt = JsonSerializer.SerializeToNode(new
        {
            seed, width, height, denoise, positive, negative, checkpoint = model.GetProperty("file"),
            manifestSha256 = model.GetProperty("sha256"), settings, vae = model.GetProperty("vae"),
            clipSkip = model.GetProperty("clip_skip"), resize = width == w && height == h ? "none" : "lanczos"
        })!.AsObject();
        receipt["positiveChunks"] = new JsonArray(chunks.Select(chunk => (JsonNode)chunk).ToArray());
        if (adapted.Trace is { } trace) receipt["prompt"] = trace;
        return graph;
    }
}
