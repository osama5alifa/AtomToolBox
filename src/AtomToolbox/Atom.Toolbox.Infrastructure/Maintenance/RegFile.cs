using System.Text.RegularExpressions;

namespace Atom.Toolbox.Infrastructure.Maintenance;

/// <summary>
/// Checks a .reg backup before it is imported with administrator rights. Accepts only what
/// "reg export" writes, and only keys inside the exported branches. Everything else is refused.
/// </summary>
internal static partial class RegFile
{
    /// <summary>Null when the text may be imported, otherwise the reason why not.</summary>
    public static string? Problem(string text, IReadOnlyCollection<string> branches)
    {
        text = text.TrimStart('\uFEFF');
        if (!text.StartsWith("Windows Registry Editor Version 5.00", StringComparison.Ordinal) || text.Contains('\0'))
        {
            return "This is not a registry backup.";
        }

        var inText = false;
        var inHex = false;
        foreach (var raw in text.Split('\n').Skip(1))
        {
            var line = raw.TrimEnd('\r');
            if (line.Contains('\r'))
            {
                return "The backup has damaged lines.";
            }
            if (line.TrimStart().StartsWith('['))
            {
                // Inside a text value too: another reader could take it for a key.
                var key = line.EndsWith(']') && line[0] == '[' && !inText && !inHex ? line[1..^1] : "";
                if (!branches.Any(b => key.Equals(b, StringComparison.OrdinalIgnoreCase) ||
                                       key.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase)))
                {
                    return $"The backup has a key that AtomToolBox never saves: {(line.Length > 120 ? line[..120] : line)}";
                }
                continue;
            }

            if (inText)
            {
                inText = !TextEnd().IsMatch(line);
                if (!inText && !WholeTextEnd().IsMatch(line))
                {
                    return "The backup has damaged lines.";
                }
            }
            else if (inHex)
            {
                if (!Hex().IsMatch(line))
                {
                    return "The backup has damaged lines.";
                }
                inHex = line.EndsWith('\\');
            }
            else if (line.Length > 0)
            {
                var value = Value().Match(line);
                if (!value.Success)
                {
                    return "The backup has damaged lines.";
                }
                inText = value.Groups["open"].Success;
                inHex = value.Groups["hex"].Success && line.EndsWith('\\');
            }
        }
        return inText || inHex ? "The backup is not complete." : null;
    }

    // "name"="text" | "name"="text that goes on in the next line | "name"=dword:0 | "name"=hex(2):00,\
    [GeneratedRegex("""^(@|"(\\.|[^"\\])*")=("(\\.|[^"\\])*"|(?<open>"(\\.|[^"\\])*)|dword:[0-9a-f]{1,8}|(?<hex>hex(\([0-9a-f]+\))?:[0-9a-f, ]*\\?))$""", RegexOptions.IgnoreCase)]
    private static partial Regex Value();

    [GeneratedRegex("""^(\\.|[^"\\])*""" + "\"")]
    private static partial Regex TextEnd();

    [GeneratedRegex("""^(\\.|[^"\\])*""" + "\"$")]
    private static partial Regex WholeTextEnd();

    [GeneratedRegex(@"^\s*[0-9a-f, ]*\\?$", RegexOptions.IgnoreCase)]
    private static partial Regex Hex();
}
