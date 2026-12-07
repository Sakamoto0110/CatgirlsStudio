using System.IO;
using System.Text.Json;

namespace CatgirlStudio.App.Studio;

/// <summary>Resolves the session's output folder and retains former folders for asset links.</summary>
internal sealed class OutputFolderSettings
{
    sealed record SavedOutput(string? Folder, string[]? PreviousFolders);

    readonly string defaultFolder;
    readonly string? settingsFile;
    string[] previous = [];

    internal string Folder { get; private set; }
    internal string? Preferred { get; private set; }
    internal bool CanChange => settingsFile is not null;
    internal string? Notice { get; private set; }
    internal event Action? Changed;

    internal OutputFolderSettings(string folder, string? settingsFile)
    {
        defaultFolder = Folder = Normalize(folder);
        this.settingsFile = settingsFile;
        if (settingsFile is null)
        {
            Prepare(Folder);
            return;
        }
        try
        {
            if (File.Exists(settingsFile) &&
                JsonSerializer.Deserialize<SavedOutput>(File.ReadAllText(settingsFile)) is { } state)
            {
                Preferred = Allowed(state.Folder);
                previous = (state.PreviousFolders ?? []).Select(Allowed).OfType<string>()
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        Refresh();
    }

    internal void Set(string? folder)
    {
        if (settingsFile is null) return;
        var preference = folder is null ? null : Allowed(folder) ??
            throw new StudioException("Escolha uma pasta fora das bibliotecas protegidas do Studio.");
        var history = new[] { Preferred, preference }.OfType<string>().Concat(previous)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var temporary = settingsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(new SavedOutput(preference, history)));
            File.Move(temporary, settingsFile, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        Preferred = preference;
        previous = history;
        Refresh(notify: true);
    }

    internal string Capture()
    {
        if (CanChange) Refresh();
        return Folder;
    }

    internal IEnumerable<string> Lookup(string? first) => new[] { first, Folder, defaultFolder }.OfType<string>()
        .Concat(previous).Distinct(StringComparer.OrdinalIgnoreCase);

    void Refresh(bool notify = false)
    {
        var folder = defaultFolder;
        string? note = null;
        if (Preferred is { } preferred)
        {
            if (TryPrepare(preferred, create: false)) folder = preferred;
            else note = $"A pasta escolhida está indisponível. Salvando em {folder}.";
        }
        if (Same(folder, defaultFolder) && !TryPrepare(defaultFolder, create: true))
            note = $"A pasta padrão está indisponível: {defaultFolder}.";
        var changed = !Same(Folder, folder) || Notice != note;
        Folder = folder;
        Notice = note;
        if (changed || notify) Changed?.Invoke();
    }

    static bool TryPrepare(string folder, bool create)
    {
        try { Prepare(folder, create); return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException) { return false; }
    }

    internal static void Prepare(string folder, bool create = true)
    {
        if (create) Directory.CreateDirectory(folder);
        else if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
        // Opening a short-lived file detects unwritable folders before a request is sent.
        foreach (var directory in new[] { folder, Path.Combine(folder, "thumbs"), Path.Combine(folder, "manifests") })
        {
            Directory.CreateDirectory(directory);
            using var check = new FileStream(Path.Combine(directory, ".studio-" + Guid.NewGuid().ToString("N") + ".tmp"),
                FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
    }

    internal static bool Same(string left, string right) => string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);
    static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    static string? Allowed(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
        try
        {
            var full = Normalize(path);
            return App.IsProtectedPath(full) ? null : full;
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException) { return null; }
    }
}
