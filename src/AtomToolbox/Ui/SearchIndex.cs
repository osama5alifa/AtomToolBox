using System.Text;

namespace Atom.Toolbox.Desktop.ViewModels;

/// <summary>One searchable thing: a page, a tweak, a repair, an app, a shortcut or a plan.</summary>
/// <param name="FocusName">The row name to scroll to and highlight after opening the page.</param>
public sealed record SearchEntry(
    string Title,
    string Subtitle,
    string Tag,
    string PageId,
    string? FocusName = null,
    string Keywords = "",
    int Boost = 0);

/// <summary>
/// In-memory ranked search. Every word of the query must match the title, keywords or
/// description (in any order). Title matches rank above keyword matches, which rank above
/// description matches; a word that is one typo away from a title word still matches.
/// Built once; a query over ~700 entries takes well under a millisecond.
/// </summary>
public sealed class SearchIndex
{
    private sealed record Prepared(SearchEntry Entry, string Title, string[] TitleWords, string Keywords, string[] KeywordWords, string Subtitle);

    private readonly Prepared[] _entries;

    public SearchIndex(IEnumerable<SearchEntry> entries)
    {
        _entries = entries
            .GroupBy(e => (e.PageId, Normalize(e.Title)))
            .Select(g => g.First())
            .Select(e =>
            {
                var title = Normalize(e.Title);
                var keywords = Normalize(e.Keywords);
                return new Prepared(e, title, Words(title), keywords, Words(keywords), Normalize(e.Subtitle));
            })
            .ToArray();
    }

    public int Count => _entries.Length;

    public IReadOnlyList<SearchEntry> Search(string query, int max = 40)
    {
        var q = Normalize(query);
        if (q.Length == 0)
        {
            return [];
        }
        var tokens = Words(q);

        var scored = new List<(Prepared Item, int Score)>();
        foreach (var item in _entries)
        {
            var score = 0;
            var matched = true;
            foreach (var token in tokens)
            {
                var tokenScore = ScoreToken(item, token);
                if (tokenScore == 0)
                {
                    matched = false;
                    break;
                }
                score += tokenScore;
            }
            if (!matched)
            {
                continue;
            }

            if (item.Title == q) score += 60;
            else if (item.Title.StartsWith(q, StringComparison.Ordinal)) score += 35;
            else if (tokens.Length > 1 && item.Title.Contains(q, StringComparison.Ordinal)) score += 20;
            score += item.Entry.Boost;
            scored.Add((item, score));
        }

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Item.Title.Length)
            .ThenBy(x => x.Item.Title, StringComparer.Ordinal)
            .Take(max)
            .Select(x => x.Item.Entry)
            .ToArray();
    }

    private static int ScoreToken(Prepared item, string token)
    {
        var best = 0;
        foreach (var word in item.TitleWords)
        {
            if (word == token) return 30;
            if (word.StartsWith(token, StringComparison.Ordinal)) best = Math.Max(best, 22);
        }
        if (best > 0) return best;
        if (item.Title.Contains(token, StringComparison.Ordinal)) return 14;

        foreach (var word in item.KeywordWords)
        {
            if (word.StartsWith(token, StringComparison.Ordinal)) return 11;
        }
        if (token.Length >= 3 && item.Keywords.Contains(token, StringComparison.Ordinal)) return 9;
        if (token.Length >= 3 && item.Subtitle.Contains(token, StringComparison.Ordinal)) return 4;

        if (token.Length >= 4)
        {
            foreach (var word in item.TitleWords.Concat(item.KeywordWords))
            {
                if (OneEditApart(word, token) ||
                    word.Length > token.Length && OneEditApart(word[..token.Length], token))
                {
                    return 8;
                }
            }
        }
        return 0;
    }

    /// <summary>Lower case, letters and digits only, single spaces: "Wi-Fi & DNS" -> "wi fi dns".</summary>
    internal static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }
        var builder = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
                space = false;
            }
            else if (!space && builder.Length > 0)
            {
                builder.Append(' ');
                space = true;
            }
        }
        return builder.ToString().TrimEnd();
    }

    private static string[] Words(string normalized) =>
        normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>True when one insertion, deletion or substitution turns <paramref name="a"/> into <paramref name="b"/>.</summary>
    internal static bool OneEditApart(string a, string b)
    {
        if (a == b) return true;
        if (Math.Abs(a.Length - b.Length) > 1) return false;
        if (a.Length > b.Length) (a, b) = (b, a);
        int i = 0, j = 0, edits = 0;
        while (i < a.Length && j < b.Length)
        {
            if (a[i] == b[j]) { i++; j++; continue; }
            if (++edits > 1) return false;
            if (a.Length == b.Length) i++;
            j++;
        }
        return edits + (b.Length - j) + (a.Length - i) <= 1;
    }
}
