namespace Atom.Toolbox.Desktop.Ui;

/// <summary>
/// The changes to Windows that run right now. Closing the app waits for them, so no tweak, repair or
/// uninstall is cut off in the middle. Reading (scans, checks) is not listed: it can stop at any time.
/// </summary>
internal static class RunningChanges
{
    private static readonly List<string> Names = [];

    public static bool Any
    {
        get
        {
            lock (Names)
            {
                return Names.Count > 0;
            }
        }
    }

    /// <summary>The user wants to close: nothing new may start, also not the next step of a series.</summary>
    public static bool Closing { get; set; }

    public static string[] List()
    {
        lock (Names)
        {
            return Names.Distinct().ToArray();
        }
    }

    public static async Task<T> Run<T>(string name, Func<Task<T>> change)
    {
        if (Closing)
        {
            throw new OperationCanceledException("AtomToolBox is closing.");
        }

        lock (Names)
        {
            Names.Add(name);
        }
        try
        {
            return await change();
        }
        finally
        {
            lock (Names)
            {
                Names.Remove(name);
            }
        }
    }

    /// <summary>True as soon as nothing runs any more, false after <paramref name="limit"/>.</summary>
    public static async Task<bool> Finished(TimeSpan limit)
    {
        for (var end = DateTime.UtcNow + limit; Any; await Task.Delay(25))
        {
            if (DateTime.UtcNow >= end)
            {
                return false;
            }
        }
        return true;
    }
}
