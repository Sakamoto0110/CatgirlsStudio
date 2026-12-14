using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using CatgirlsStudio.Core;

namespace CatgirlsStudio.App.Studio;

/// <summary>The saved NPCs, in npcs.json next to the favorites (%AppData%\CatgirlStudio).
/// Newest first. Every change is written at once.</summary>
internal sealed class NpcBook
{
    static string FilePath => Path.Combine(AppPaths.Data, "npcs.json");
    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    readonly PromptEngine engine;
    readonly List<Npc> all = [];

    public IReadOnlyList<Npc> All => all;
    /// <summary>Raised after an NPC is added, changed or deleted.</summary>
    public event Action? Changed;

    public NpcBook(PromptEngine engine)
    {
        this.engine = engine;
        Load();
    }

    public Npc? Find(string? id) => id is null ? null : all.FirstOrDefault(n => n.Id == id);

    /// <summary>A new NPC from the fields on screen: who she is, and how she usually looks.</summary>
    public Npc Create(string name, Selection look)
    {
        var npc = new Npc
        {
            Id = "npc-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4],
            Name = name.Trim(),
            Look = look.Clone()
        };
        all.Insert(0, npc);
        Save();
        return npc;
    }

    /// <summary>Call after changing an NPC: it is dated and written.</summary>
    public void Touch(Npc npc)
    {
        npc.Updated = DateTimeOffset.Now;
        Save();
    }

    public void Delete(Npc npc)
    {
        if (all.Remove(npc)) Save();
    }

    /// <summary>Reads the file again (the self-test checks that an NPC comes back as saved).</summary>
    public void Reload()
    {
        all.Clear();
        Load();
        Changed?.Invoke();
    }

    void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return;
            foreach (var e in doc.RootElement.EnumerateArray())
                if (Npc.FromJson(e, engine) is { } npc) all.Add(npc);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // an unreadable file: start with none rather than fail to open
        }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Data);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, new JsonArray(all.Select(n => (JsonNode)n.ToJson()).ToArray()).ToJsonString(Pretty));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // keep working with what is in memory
        }
        Changed?.Invoke();
    }
}
