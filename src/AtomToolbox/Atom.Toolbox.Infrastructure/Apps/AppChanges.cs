namespace Atom.Toolbox.Infrastructure.Apps;

/// <summary>
/// Counts installs and removals made by this app. The app lists remember the number they were read
/// at, so a list read before a change is never shown as current.
/// </summary>
internal static class AppChanges
{
    private static int _count;

    public static int Count => Volatile.Read(ref _count);

    public static void Add() => Interlocked.Increment(ref _count);
}
