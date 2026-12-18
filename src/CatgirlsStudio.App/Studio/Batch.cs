using System.IO;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.App.Studio;

internal enum JobState
{
    /// <summary>In the list, not sent yet ("Gerar" sends it).</summary>
    Waiting,
    /// <summary>Sent to the queue, waiting for a free slot.</summary>
    Queued,
    Running,
    Done,
    Failed
}

/// <summary>One image of a batch: what to send, and how it went.</summary>
internal sealed class BatchJob
{
    /// <summary>What it varies: a <see cref="Variants"/> axis, "repeat" or "current".</summary>
    public required string Axis { get; init; }
    /// <summary>The second line of the tile ("Expressão", "Cópia 2 de 3").</summary>
    public required string Kind { get; init; }
    /// <summary>The first line of the tile ("Sorriso doce").</summary>
    public required string Label { get; init; }
    /// <summary>The fields this image is made with (saved in its .json).</summary>
    public required Selection Selection { get; init; }
    /// <summary>The prompt of a new image, or the change request of an edit.</summary>
    public required string Prompt { get; init; }
    public SceneComposition? Scene { get; init; }
    public int? Seed { get; init; }
    public bool HandEdited { get; init; }
    internal WorkbenchCatalog? Catalog { get; init; }
    /// <summary>The image this job edits (or, with <see cref="UsesReference"/>, attaches as the
    /// character reference); null for a new image.</summary>
    public StoredImage? Source { get; init; }
    /// <summary>A new scene with <see cref="Source"/> attached as the reference for who she is,
    /// rather than an edit of it: <see cref="Prompt"/> is a whole prompt, at the selection's size.</summary>
    public bool UsesReference { get; init; }
    /// <summary>The NPC the image is for, saved in its .json.</summary>
    public NpcTag? Npc { get; init; }
    /// <summary>The option it shows (an expression, outfit or pose id), for the NPC's set.</summary>
    public string OptionId { get; init; } = "";

    public int Number { get; set; }
    public JobState State { get; set; }
    internal long QueueOrder { get; set; }
    /// <summary>Model and quality, taken from the studio panel when the job is sent.</summary>
    public string? Model { get; set; }
    public string? Quality { get; set; }
    public DateTime Started { get; set; }
    public string? Error { get; set; }
    public string? UpscaleWarning { get; set; }
    internal GenerationOptions? Options { get; set; }
    public StoredImage? Image { get; set; }
    public double? Cost { get; set; }

    /// <summary>An image goes with the request (an edit, or a scene with a reference): it costs input too.</summary>
    public bool IsEdit => Source is not null;
    public string Size => Source is not null && !UsesReference ? Source.InputSize : Pricing.Sizes[Generation.FormatOf(Selection)];
    public double Estimate(string quality) => Pricing.Estimate(quality, Size, 1);
    public int Seconds => (int)(DateTime.Now - Started).TotalSeconds;
}

/// <summary>
/// The batch: jobs added from the batch window and sent a few at a time. Each image is saved as
/// soon as it arrives, a failed job does not stop the others, and any failed job can go again on
/// its own. Runs on the UI thread, like the rest of the studio.
/// </summary>
internal sealed class BatchQueue(Generation gen)
{
    /// <summary>Requests in flight at once: quicker than one by one, gentle on the API's rate limit.</summary>
    public const int Parallel = 2;

    readonly List<BatchJob> jobs = [];

    public IReadOnlyList<BatchJob> Jobs => jobs;
    /// <summary>Saved with each image, so a later gallery can group a batch.</summary>
    public string Id { get; private set; } = NewId();
    /// <summary>Raised when jobs come or go and when one changes state.</summary>
    public event Action? Changed;
    /// <summary>Raised when a job's image is saved, before <see cref="Changed"/>.</summary>
    public event Action<BatchJob>? Finished;

    public int Count(JobState state) => jobs.Count(j => j.State == state);
    long nextQueueOrder;
    /// <summary>Something is generating or about to.</summary>
    public bool Busy => jobs.Any(j => j.State is JobState.Queued or JobState.Running);
    /// <summary>What the API reported for this batch's images.</summary>
    public double Spent => jobs.Sum(j => j.Cost ?? 0);

    static string NewId() => DateTime.Now.ToString("yyyyMMdd-HHmmss");

    public void Add(IEnumerable<BatchJob> more)
    {
        if (jobs.Count == 0) Id = NewId();
        foreach (var j in more)
        {
            j.Number = jobs.Count == 0 ? 1 : jobs.Max(x => x.Number) + 1;
            j.State = JobState.Waiting;
            jobs.Add(j);
        }
        Changed?.Invoke();
    }

    /// <summary>Takes a job out of the list (its image, if any, stays in the gallery).</summary>
    public void Remove(BatchJob job)
    {
        if (job.State != JobState.Running && jobs.Remove(job)) Changed?.Invoke();
    }

    /// <summary>Takes out everything except the images being generated right now.</summary>
    public void Clear()
    {
        jobs.RemoveAll(j => j.State != JobState.Running);
        Changed?.Invoke();
    }

    /// <summary>Sends every job that is waiting (or only those <paramref name="which"/> picks).</summary>
    public void Start(string model, string quality, Func<BatchJob, bool>? which = null) =>
        Send(jobs.Where(j => j.State == JobState.Waiting && (which is null || which(j))), model, quality);

    /// <summary>Sends one failed job again.</summary>
    public void Retry(BatchJob job, string model, string quality)
    {
        if (job.State == JobState.Failed) Send([job], model, quality);
    }

    public void RetryFailed(string model, string quality, Func<BatchJob, bool>? which = null) =>
        Send(jobs.Where(j => j.State == JobState.Failed && (which is null || which(j))), model, quality);

    /// <summary>Jobs still in the queue go back to waiting; the ones already generating finish
    /// (the API charges for them either way).</summary>
    public void Stop(Func<BatchJob, bool>? which = null)
    {
        foreach (var j in jobs.Where(j => j.State == JobState.Queued && (which is null || which(j)))) j.State = JobState.Waiting;
        Changed?.Invoke();
    }

    void Send(IEnumerable<BatchJob> list, string model, string quality)
    {
        var active = jobs.FirstOrDefault(job => job.State is JobState.Queued or JobState.Running)?.Options;
        var options = gen.CaptureOptions(active?.Folder);
        foreach (var j in list.ToList())
        {
            if (j.State == JobState.Failed && j.Model is { } previous &&
                !Pricing.Models.ContainsKey(previous))
            {
                j.Error = "O modelo anterior não está disponível nesta versão.";
                continue;
            }
            // Retrying an early tile must not jump ahead of previously queued jobs.
            j.QueueOrder = ++nextQueueOrder;
            j.State = JobState.Queued;
            j.Model = model;
            j.Quality = quality;
            j.Error = null;
            j.UpscaleWarning = null;
            j.Options = options;
        }
        Pump();
        Changed?.Invoke();
    }

    void Pump()
    {
        while (jobs.Count(j => j.State == JobState.Running) < Parallel && jobs.Where(j => j.State == JobState.Queued).MinBy(j => j.QueueOrder) is { } next)
            _ = Run(next); // marks the job Running before its first await
    }

    async Task Run(BatchJob job)
    {
        job.State = JobState.Running;
        job.Started = DateTime.Now;
        Changed?.Invoke();
        try
        {
            var tag = new BatchTag(Id, job.Number, job.Kind + ": " + job.Label);
            var request = job.Scene is not null ? await gen.ForScene(job, tag) : job.Source is { } source
                ? job.UsesReference
                    ? await Generation.FromReference(source, job.Prompt, job.Selection, job.Model!, job.Quality!, tag, job.Npc)
                    : await Generation.EditOf(source, job.Prompt, job.Selection, job.Model!, job.Quality!, tag, job.Npc)
                : Generation.New(job.Selection, job.Prompt, job.Model!, job.Quality!, 1, job.HandEdited, tag, job.Npc);
            var outcome = await gen.Run(request with { Catalog = job.Catalog }, job.Options!);
            job.Image = outcome.Images[0];
            job.Cost = outcome.Cost;
            job.UpscaleWarning = outcome.UpscaleWarning;
            job.State = JobState.Done;
        }
        catch (StudioException e) { Fail(job, e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or FormatException or NotSupportedException)
        {
            Fail(job, "Não deu para salvar ou ler a imagem: " + e.Message);
        }
        // the rest of the batch goes on whatever one image does; the message stays on that job
        catch (Exception e) { Fail(job, "Erro inesperado: " + e.Message); }
        finally
        {
            // the image is saved whatever a listener does with it
            if (job.State == JobState.Done)
                try { Finished?.Invoke(job); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }
            Pump();
            Changed?.Invoke();
        }
    }

    static void Fail(BatchJob job, string message)
    {
        job.State = JobState.Failed;
        job.Error = message;
    }
}
