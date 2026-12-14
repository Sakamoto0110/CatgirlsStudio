using System.IO;

namespace CatgirlsStudio.App.Studio;

internal sealed record UpscaleOptions(int Scale, bool Tta);

/// <summary>Shares one local upscaler between manual actions and all generation queues.</summary>
internal sealed class ImageUpscaling(
    ImageStore store, Func<string, UpscaleOptions, CancellationToken, Task<byte[]>>? render = null)
{
    readonly SemaphoreSlim queue = new(1);
    readonly CancellationTokenSource stopping = new();

    internal void Stop() => stopping.Cancel();

    internal async Task<string> Run(StoredImage original, UpscaleOptions options, CancellationToken ct = default)
    {
        if (original.IsUpscaled) throw new StudioException("Escolha a imagem original para ampliar.");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stopping.Token);
        await queue.WaitAsync(linked.Token);
        try
        {
            if (store.UpscaledPath(original, options.Scale, options.Tta) is { } existing) return existing;
            return await Task.Run(async () =>
            {
                var bytes = await (render ?? Upscaler.Upscale)(original.Path, options, linked.Token);
                linked.Token.ThrowIfCancellationRequested();
                return store.SaveUpscaled(original, options, bytes);
            }, linked.Token);
        }
        finally { queue.Release(); }
    }

    internal static bool CanReport(Exception e) => e is StudioException or IOException or UnauthorizedAccessException or
        System.ComponentModel.Win32Exception or NotSupportedException or ArgumentException or FormatException or OperationCanceledException;
}
