using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CatgirlStudio.Core;

namespace CatgirlStudio.App.Studio;

/// <summary>Build an API-format graph using only nodes bundled with ComfyUI.</summary>
internal static class LocalWorkflow
{
    internal static AdaptedPrompt Encode(string key, PromptAdapterInput input)
    {
        var prompt = input.EffectiveText;
        var count = input.ParticipantCount;
        var prefix = key switch
        {
            "pony" => "score_9, score_8_up, score_7_up, rating_safe, ",
            "illustrious" => "masterpiece, best quality, ",
            "noobai" => "masterpiece, best quality, newest, highres, ",
            _ => ""
        };
        var negative = key switch
        {
            "pony" => "score_6, score_5, score_4, worst quality, low quality, blurry, watermark",
            "illustrious" => "lowres, worst quality, bad anatomy, jpeg artifacts, signature, watermark",
            "noobai" => "worst quality, old, early, low quality, lowres, signature, username, logo, bad hands, mutated hands",
            "realvis" => "deformed pupils, blurry, low quality, watermark, duplicate, jpeg artifacts",
            _ => "blurry, low quality, deformed, watermark"
        };
        negative = "nsfw, nude, naked, topless, undressing, exposed breasts, nipples, underwear, lingerie, explicit, child, " +
            "multiple views, character sheet, collage, comic panels, duplicate, " + negative;
        if (input.ManualText is not null) return new(prefix + prompt, negative);

        // CLIP can amplify a forbidden object when a prose instruction names it.
        // Keep the Studio original in the sidecar, with the actual conditioning alongside it.
        if (count == 1)
        {
            prefix += "1girl, solo, adult woman, fully clothed, ";
            negative += ", multiple girls, group, twins";
            if (prompt.Contains("cat-girl", StringComparison.OrdinalIgnoreCase)) prefix += "cat ears, cat tail, ";
        }
        else if (count == 2) prefix += "2girls, adult women, fully clothed, ";
        var cues = new List<string>();
        foreach (var line in prompt.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line is "Scene" or "Participant 1" or "Participant 2" || line.StartsWith("Frame:") ||
                line.StartsWith("Format:") || line.StartsWith("Create a completely new") ||
                line.StartsWith("Keep the image free") || line.StartsWith("Use the attached image")) continue;
            var cue = Regex.Replace(line, @"^(Camera|Pose|Background|Expression|Style|Palette|Mood|Focus|Action|Lighting|Color):\s*", "");
            // CLIP can turn a viewpoint into a physical camera in the subject's hands.
            if (line.StartsWith("Camera:"))
                cue = Regex.Replace(cue, @"(?i)\bcamera at eye level\b", "eye-level view");
            cue = Regex.Replace(cue, @"(?i)\b(Modest, non-revealing clothing:|Avoid |(?:with )?no |not sensual|do not |without )[^.]*", "");
            cue = Regex.Replace(cue, @"(?i)Create a [^.]*\d+x\d+\.", "");
            cue = Regex.Replace(cue, @"(?i)\b(Draw the hair|Draw the clothing|Give clothing|Include the cat ears)[^.]*\.", "");
            cue = cue.Replace("An adult cat-girl with ", "").Replace("She wears ", "")
                .Replace("that clearly comes out from her lower back and curves up in a gentle S shape", "");
            cue = Regex.Replace(cue, @"[,. ]{2,}", ", ").Trim(' ', ',', '.');
            if (cue.Length == 0) continue;
            if (line.StartsWith("Camera:") && count == 1) cues.Insert(0, cue);
            else cues.Add(cue);
        }
        return new(prefix + string.Join(", ", cues), negative);
    }

    internal static JsonObject Build(JsonElement model, ImageRequest request, string? input, ulong seed, out JsonObject receipt)
    {
        string key = model.GetProperty("key").GetString()!;
        var settings = model.GetProperty("settings");
        var body = request.Body;
        var text = body["prompt"]!.GetValue<string>();
        var count = request.Scene is null ? 1 : SceneDraft.Parse(request.Scene.Document).ActiveCharacterIds.Count;
        var (positive, negative) = PromptAdapters.Select(PromptImageProvider.ComfyUi, key)(
            new PromptAdapterInput(text, request.HandEdited ? text : null, count));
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
        Add("3", "CLIPTextEncode", new { text = positive, clip });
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
            denoise, model = Link("1"), positive = Link("3"), negative = Link("4"), latent_image = latent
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
        return graph;
    }
}
