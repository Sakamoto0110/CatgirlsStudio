using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CatgirlStudio.App.Studio;

/// <summary>Local-only transport. The server is started on demand and never opens a browser.</summary>
internal static class LocalGeneration
{
    const string Root = @"D:\LLMs";
    const string Launcher = Root + @"\runtimes\start_comfyui.ps1";
    const string Manifest = Root + @"\configurations\models_manifest.json";
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        { BaseAddress = new Uri("http://127.0.0.1:8188/"), Timeout = TimeSpan.FromSeconds(30) };
    static readonly SemaphoreSlim Startup = new(1);
    static readonly SemaphoreSlim Queue = new(1);
    static Process? owned;
    static readonly Dictionary<string, JsonElement> Profiles = Load();
    static readonly IReadOnlyDictionary<string, string> SupportedModels = new Dictionary<string, string>
    {
        ["local:sd15"] = "SD 1.5", ["local:sdxl"] = "SDXL Base 1.0", ["local:pony"] = "Pony V6 XL",
        ["local:illustrious"] = "Illustrious XL 0.1", ["local:noobai"] = "NoobAI XL 1.1",
        ["local:realvis"] = "Realistic Vision 6.0"
    };
    public static IReadOnlyDictionary<string, string> Models { get; } = Profiles.ToDictionary(
        x => x.Key, x => SupportedModels.GetValueOrDefault(x.Key) ?? x.Value.GetProperty("name").GetString()!);
    public static IReadOnlyDictionary<string, string> SelectableModels => Enabled || Available ? Models : SupportedModels;
    public static bool Available => Models.Count != 0;
    public static bool Enabled { get; set; }
    public static string Status { get; private set; } = Available ? "Sob demanda" : "ComfyUI não encontrado";
    public static bool IsLocal(string model) => model.StartsWith("local:", StringComparison.Ordinal);

    static Dictionary<string, JsonElement> Load()
    {
        try
        {
            if (!File.Exists(Launcher)) return [];
            using var doc = JsonDocument.Parse(File.ReadAllBytes(Manifest));
            return doc.RootElement.GetProperty("models").EnumerateArray()
                .Where(m => m.GetProperty("name").GetString() is { Length: > 0 } &&
                    File.Exists(Path.Combine(Root, "models", "checkpoints", m.GetProperty("file").GetString()!)) &&
                    (m.GetProperty("vae").GetString() is not string vae || File.Exists(Path.Combine(Root, "models", "vae", vae))))
                .ToDictionary(m => "local:" + m.GetProperty("key").GetString(), m => m.Clone());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or
            KeyNotFoundException or InvalidOperationException or ArgumentException) { return []; }
    }

    static async Task<bool> Ready(CancellationToken ct)
    {
        try
        {
            var stats = await Http.GetFromJsonAsync<JsonObject>("system_stats", ct);
            var gpu = stats?["devices"]?.AsArray().FirstOrDefault(d => d?["type"]?.ToString() == "cuda");
            if (gpu is null) throw new StudioException("ComfyUI sem CUDA. Confira a GPU e reinicie o servidor.");
            Status = gpu["name"]!.ToString();
            return true;
        }
        catch (HttpRequestException e) when (e.StatusCode is null) { return false; }
    }

    static IEnumerable<string> PowerShellHosts()
    {
        // Desktop shortcuts may inherit a PATH without the Store's app execution aliases.
        var apps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "PowerShell", "7", "pwsh.exe");
        yield return Path.Combine(apps, "Microsoft.PowerShell_8wekyb3d8bbwe", "pwsh.exe");
        yield return Path.Combine(apps, "pwsh.exe");
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var directory = entry.Trim().Trim('"');
            if (Path.IsPathFullyQualified(directory)) yield return Path.Combine(directory, "pwsh.exe");
        }
    }

    static Process StartServer()
    {
        foreach (var host in PowerShellHosts().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(host)) continue;
            var start = new ProcessStartInfo(host)
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Root, ArgumentList = { "-NoProfile", "-NonInteractive", "-File", Launcher }
            };
            start.Environment.Remove(OpenAiImages.KeyVariable);
            start.Environment.Remove("OPENAI_API_KEY");
            try { return Process.Start(start) ?? throw new StudioException("Não foi possível iniciar o ComfyUI."); }
            catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode is 2 or 3)
            {
                // An app execution alias can exist even if its target was removed.
                continue;
            }
        }
        throw new StudioException("PowerShell 7 (pwsh.exe) não encontrado. Instale-o ou ative seu alias no Windows.");
    }

    public static async Task StartAsync(CancellationToken ct)
    {
        if (!Enabled || !Available) throw new StudioException("Geração local desativada ou indisponível.");
        await Startup.WaitAsync(ct);
        try
        {
            if (await Ready(ct)) return;
            Status = "Iniciando ComfyUI…";
            if (owned is null || owned.HasExited)
            {
                owned?.Dispose();
                owned = null;
                owned = StartServer();
            }
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromMinutes(4))
            {
                await Task.Delay(1000, ct);
                if (owned is null || owned.HasExited) break;
                if (await Ready(ct)) return;
            }
            throw new StudioException(@"O ComfyUI não iniciou. Confira os logs em D:\LLMs\logs.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Status = "Indisponível";
            throw new StudioException("Servidor local: " + e.Message);
        }
        finally { Startup.Release(); }
    }

    public static void Shutdown()
    {
        // Never stop an instance the user started independently.
        var process = owned;
        owned = null;
        if (process is null) return;
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        { Trace.WriteLine(e.Message); }
        finally { process.Dispose(); }
    }

    internal static ulong RandomSeed() => (ulong)Random.Shared.NextInt64(1L << 52);

    internal static ulong[] Seeds(int count, ulong? fixedSeed)
    {
        if (count is < 1 or > 10) throw new StudioException("Quantidade inválida.");
        var seeds = new ulong[count];
        for (int i = 0; i < count; i++) seeds[i] = fixedSeed ?? RandomSeed();
        return seeds;
    }

    public static async Task<ApiResult> GenerateAsync(ImageRequest request, IReadOnlyList<ulong> seeds, CancellationToken ct)
    {
        var body = request.Body;
        var model = body["model"]!.ToString();
        if (!Profiles.TryGetValue(model, out var profile)) throw new StudioException("Modelo local indisponível.");
        if (body["background"]?.ToString() == "transparent")
            throw new StudioException("Os modelos locais exigem um fundo opaco.");
        var sources = body["images"]?.AsArray();
        if (sources is { Count: not 1 }) throw new StudioException("O modo local aceita uma imagem de entrada.");
        await Queue.WaitAsync(ct);
        try
        {
            await StartAsync(ct);
            string? input = null;
            byte[]? uploaded = null;
            if (sources is not null)
            {
                var url = sources[0]?["image_url"]?.ToString();
                const string prefix = "data:image/png;base64,";
                if (url is null || !url.StartsWith(prefix, StringComparison.Ordinal))
                    throw new StudioException("A referência local precisa ser um PNG.");
                input = $"studio-{Guid.NewGuid():N}.png";
                using var form = new MultipartFormDataContent();
                uploaded = Convert.FromBase64String(url[prefix.Length..]);
                form.Add(new ByteArrayContent(uploaded), "image", input);
                using var upload = await Http.PostAsync("upload/image", form, ct);
                upload.EnsureSuccessStatusCode();
                if ((await upload.Content.ReadFromJsonAsync<JsonObject>(ct))?["name"]?.ToString() != input)
                    throw new StudioException("O ComfyUI não confirmou a referência.");
            }
            var images = new List<byte[]>();
            var jobs = new JsonArray();
            foreach (var seed in seeds)
            {
                var graph = LocalWorkflow.Build(profile, request, input, seed, out var settings);
                using var sent = await Http.PostAsJsonAsync("prompt", new { prompt = graph }, ct);
                if (!sent.IsSuccessStatusCode)
                    throw new StudioException($"ComfyUI recusou o fluxo ({(int)sent.StatusCode}). Verifique o modelo e o VAE.");
                var id = (await sent.Content.ReadFromJsonAsync<JsonObject>(ct))?["prompt_id"]?.ToString();
                if (!Guid.TryParse(id, out _)) throw new StudioException("Resposta do ComfyUI sem identificador.");
                settings["promptId"] = id;
                jobs.Add(settings);
                images.Add(await Receive(id!, ct));
            }
            // A shared external server may use a different input directory.
            // Only clean our acknowledged, byte-identical upload after all jobs finish.
            if (input is not null && uploaded is not null)
            {
                var path = Path.Combine(Root, "workflows", "input", input);
                try
                {
                    if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(uploaded))
                        File.Delete(path);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine(e.Message); }
            }
            return new ApiResult(images, new JsonObject { ["jobs"] = jobs }, jobs[0]!["promptId"]!.ToString());
        }
        catch (Exception e) when (e is not StudioException && !ct.IsCancellationRequested)
        {
            Status = "Falha local";
            throw new StudioException("Falha na geração local: " + e.Message);
        }
        finally { Queue.Release(); }
    }

    static async Task<byte[]> Receive(string id, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromMinutes(15))
        {
            await Task.Delay(500, ct);
            var history = await Http.GetFromJsonAsync<JsonObject>("history/" + id, ct);
            if (history?[id] is not JsonObject job) continue;
            if (job["status"]?["status_str"]?.ToString() == "error")
                throw new StudioException(@"ComfyUI não concluiu a imagem. Confira a VRAM e D:\LLMs\logs.");
            var file = job["outputs"]?["10"]?["images"]?[0] ?? throw new StudioException("O fluxo não produziu uma imagem.");
            var query = string.Join("&", new[] { "filename", "subfolder", "type" }
                .Select(k => k + "=" + Uri.EscapeDataString(file[k]?.ToString() ?? "")));
            var bytes = await Http.GetByteArrayAsync("view?" + query, ct);
            if (!bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
                throw new StudioException("Imagem local inválida.");
            return bytes;
        }
        throw new StudioException("Tempo limite local atingido. Confira a fila antes de repetir.");
    }
}
