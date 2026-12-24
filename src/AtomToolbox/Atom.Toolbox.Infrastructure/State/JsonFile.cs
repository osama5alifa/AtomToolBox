using System.Text.Json;
using System.Text.Json.Serialization;
using Atom.Toolbox.Infrastructure.Security;

namespace Atom.Toolbox.Infrastructure.State;

/// <summary>Crash-safe JSON persistence for the small per-user state files.</summary>
internal static class JsonFile
{
    /// <summary>Files that exist but could not be read. The first save keeps a copy instead of replacing them.</summary>
    private static readonly HashSet<string> Unread = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A file could not be read or saved; the app writes this to its log.</summary>
    public static event Action<string, Exception>? Failed;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static T Read<T>(string path, T fallback)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.Exists(path)
                    ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? fallback
                    : fallback;
            }
            catch (JsonException ex)
            {
                Failed?.Invoke(path, ex);
                KeepDamaged(path);
                return fallback;
            }
            catch (IOException) when (attempt < 6)
            {
                Thread.Sleep(50); // A backup or virus scanner has it open for a moment.
            }
            catch (Exception ex)
            {
                lock (Unread)
                {
                    Unread.Add(path);
                }
                Failed?.Invoke(path, ex);
                return fallback;
            }
        }
    }

    /// <summary>False when it was not saved. Saving must never take the UI down.</summary>
    public static bool Write<T>(string path, T value)
    {
        try
        {
            WriteOrThrow(path, value);
            return true;
        }
        catch (Exception ex)
        {
            Failed?.Invoke(path, ex);
            return false;
        }
    }

    public static void WriteOrThrow<T>(string path, T value)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        Links.Refuse(path, Path.GetDirectoryName(directory)!);

        // A new file with a random name: nobody can prepare it, and the move replaces a link, not its target.
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, Options);
            }
            lock (Unread)
            {
                if (Unread.Contains(path))
                {
                    if (File.Exists(path))
                    {
                        File.Move(path, path + ".damaged", overwrite: true); // Fails while it is still locked: then nothing is replaced.
                    }
                    Unread.Remove(path);
                }
            }
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception)
        {
            File.Delete(temp);
            throw;
        }
    }

    /// <summary>The next save would replace an unreadable file. Keep a copy, so nothing is lost silently.</summary>
    private static void KeepDamaged(string path)
    {
        try
        {
            // Moved, not copied: a planted link would otherwise bring the content of a protected file here.
            Links.Refuse(path, Path.GetDirectoryName(Path.GetDirectoryName(path)!)!);
            File.Move(path, path + ".damaged", overwrite: true);
        }
        catch (Exception)
        {
            // Best effort.
        }
    }
}
