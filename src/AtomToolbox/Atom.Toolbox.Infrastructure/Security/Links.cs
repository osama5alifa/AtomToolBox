namespace Atom.Toolbox.Infrastructure.Security;

/// <summary>
/// The app is elevated but some of its files live in the user's profile. A normal program could
/// replace one of those folders by a link and so make this app write somewhere else.
/// </summary>
internal static class Links
{
    /// <summary>True when the path itself, or a folder above it and below <paramref name="trustedRoot"/>, is a link.</summary>
    public static bool Any(string path, string trustedRoot)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(trustedRoot));
        var current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!current.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        for (; !string.Equals(current, root, StringComparison.OrdinalIgnoreCase); current = Path.GetDirectoryName(current)!)
        {
            // FileInfo reads the link itself, also for a folder. A missing path has no attributes (-1).
            var attributes = new FileInfo(current).Attributes;
            if ((int)attributes != -1 && attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return true;
            }
        }
        return false;
    }

    public static void Refuse(string path, string trustedRoot)
    {
        if (Any(path, trustedRoot))
        {
            throw new IOException($"{path} is a link to another place, so nothing was written there.");
        }
    }
}
