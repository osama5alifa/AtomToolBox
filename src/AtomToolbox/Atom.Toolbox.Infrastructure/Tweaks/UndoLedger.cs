using System.Text;
using System.Text.Json;

namespace Atom.Toolbox.Infrastructure.Tweaks;

/// <summary>What one tweak found and what it left. States are the texts of <see cref="SystemState"/>.</summary>
internal sealed class UndoEntry
{
    public string Tweak { get; set; } = "";
    public string? Before { get; set; }
    public string? After { get; set; }

    /// <summary>False from the moment before the change until it finished, so a crash leaves it false.</summary>
    public bool Applied { get; set; }

    /// <summary>True once an undo started to put this setting back.</summary>
    public bool Undoing { get; set; }

    public bool Unfinished => !Applied || Undoing;
}

internal sealed class UndoDocument
{
    /// <summary>Setting → the tweaks that changed it, oldest first.</summary>
    public Dictionary<string, List<UndoEntry>> Targets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Registry keys that did not exist before a tweak wrote into them.</summary>
    public HashSet<string> CreatedKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// The saved state behind "undo", in a folder only administrators can open. It is written to disk
/// before a tweak changes anything. Each call reads the file again, so two sessions stay correct.
/// </summary>
public class UndoLedger(Func<string> directory)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly object _gate = new();

    internal T Read<T>(Func<UndoDocument, T> read)
    {
        lock (_gate)
        {
            return read(Load());
        }
    }

    internal void Update(Action<UndoDocument> change)
    {
        lock (_gate)
        {
            using (Exclusive())
            {
                var document = Load();
                change(document);
                foreach (var empty in document.Targets.Where(t => t.Value.Count == 0).Select(t => t.Key).ToArray())
                {
                    document.Targets.Remove(empty);
                }
                Save(JsonSerializer.Serialize(document, Options));
            }
        }
    }

    private UndoDocument Load()
    {
        var text = LoadText();
        if (text is null)
        {
            return new UndoDocument();
        }
        var raw = JsonSerializer.Deserialize<UndoDocument>(text) ?? new UndoDocument();
        return new UndoDocument
        {
            Targets = new Dictionary<string, List<UndoEntry>>(raw.Targets, StringComparer.OrdinalIgnoreCase),
            CreatedKeys = new HashSet<string>(raw.CreatedKeys, StringComparer.OrdinalIgnoreCase)
        };
    }

    private string FilePath => Path.Combine(directory(), "undo.json");

    /// <summary>The newest readable record. A damaged file is kept for a look, never overwritten.</summary>
    protected virtual string? LoadText()
    {
        var path = FilePath;
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            if (!File.Exists(candidate))
            {
                continue;
            }
            var text = File.ReadAllText(candidate);
            try
            {
                using var _ = JsonDocument.Parse(text);
                return text;
            }
            catch (JsonException)
            {
                File.Copy(candidate, candidate + ".damaged", overwrite: true);
            }
        }
        return null;
    }

    protected virtual void Save(string text)
    {
        var path = FilePath;
        var temp = path + ".new";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }
        if (File.Exists(path))
        {
            File.Replace(temp, path, path + ".bak");
        }
        else
        {
            File.Move(temp, path);
        }
    }

    protected virtual IDisposable? Exclusive()
    {
        var path = Path.Combine(directory(), "undo.lock");
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (attempt < 100)
            {
                Thread.Sleep(50);
            }
        }
    }
}
