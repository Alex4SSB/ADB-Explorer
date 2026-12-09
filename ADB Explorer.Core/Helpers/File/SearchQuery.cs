using System.Text;
using System.Text.RegularExpressions;

namespace ADB_Explorer.Helpers;

/// <summary>
/// How a search box query matches a name, shared by both apps: a plain substring, or (with an unescaped
/// <c>* ? [...]</c>) the same glob dialect as device-side <c>find</c>.
/// </summary>
public static class SearchQuery
{
    /// <summary>Matches a search query: plain substring, or (if it has an unescaped <c>* ? [...]</c>)
    /// the same glob dialect as device-side <c>find</c>.</summary>
    public static bool Matches(string text, string query, bool caseSensitive)
    {
        if (string.IsNullOrEmpty(query))
            return true;

        if (!PathHelper.ContainsWildcard(query))
            return text.Contains(query, caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

        return GetWildcardRegex(query, caseSensitive).IsMatch(text);
    }

    private static (string Query, bool CaseSensitive, Regex Regex)? _cachedWildcardRegex;

    private static Regex GetWildcardRegex(string query, bool caseSensitive)
    {
        if (_cachedWildcardRegex is { } cached && cached.Query == query && cached.CaseSensitive == caseSensitive)
            return cached.Regex;

        var options = RegexOptions.Singleline | (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
        var regex = new Regex(WildcardToRegexPattern(query), options);
        _cachedWildcardRegex = (query, caseSensitive, regex);

        return regex;
    }

    /// <summary>Translates a POSIX <c>fnmatch</c>-style glob (<c>* ? [...] [!...] \x</c>) to an anchored regex pattern.</summary>
    private static string WildcardToRegexPattern(string query)
    {
        var sb = new StringBuilder("^");

        for (int i = 0; i < query.Length; i++)
        {
            var c = query[i];

            if (c == '\\' && i + 1 < query.Length)
                sb.Append(Regex.Escape(query[++i].ToString()));
            else if (c == '*')
                sb.Append(".*");
            else if (c == '?')
                sb.Append('.');
            else if (c == '[' && query.IndexOf(']', i + 1) is var end && end > i)
            {
                var cls = query[(i + 1)..end];
                sb.Append('[').Append(cls.StartsWith('!') ? "^" + cls[1..] : cls).Append(']');
                i = end;
            }
            else
                sb.Append(Regex.Escape(c.ToString()));
        }

        return sb.Append('$').ToString();
    }

    /// <summary>Same translation as <see cref="WildcardToRegexPattern"/>, except every run of literal
    /// (non-wildcard) characters is wrapped in its own capturing group, so a successful match can report
    /// where in the text each literal segment of the query landed - <c>* ? [...]</c> match "anything", so
    /// they aren't part of any group and don't get highlighted.</summary>
    private static string WildcardToHighlightRegexPattern(string query)
    {
        var sb = new StringBuilder("^");
        var literal = new StringBuilder();

        void FlushLiteral()
        {
            if (literal.Length == 0)
                return;

            sb.Append('(').Append(literal).Append(')');
            literal.Clear();
        }

        for (int i = 0; i < query.Length; i++)
        {
            var c = query[i];

            if (c == '\\' && i + 1 < query.Length)
                literal.Append(Regex.Escape(query[++i].ToString()));
            else if (c == '*')
            {
                FlushLiteral();
                sb.Append(".*");
            }
            else if (c == '?')
            {
                FlushLiteral();
                sb.Append('.');
            }
            else if (c == '[' && query.IndexOf(']', i + 1) is var end && end > i)
            {
                FlushLiteral();
                var cls = query[(i + 1)..end];
                sb.Append('[').Append(cls.StartsWith('!') ? "^" + cls[1..] : cls).Append(']');
                i = end;
            }
            else
                literal.Append(Regex.Escape(c.ToString()));
        }

        FlushLiteral();
        return sb.Append('$').ToString();
    }

    private static (string Query, bool CaseSensitive, Regex Regex)? _cachedWildcardHighlightRegex;

    private static Regex GetWildcardHighlightRegex(string query, bool caseSensitive)
    {
        if (_cachedWildcardHighlightRegex is { } cached && cached.Query == query && cached.CaseSensitive == caseSensitive)
            return cached.Regex;

        var options = RegexOptions.Singleline | (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
        var regex = new Regex(WildcardToHighlightRegexPattern(query), options);
        _cachedWildcardHighlightRegex = (query, caseSensitive, regex);

        return regex;
    }

    /// <summary>For a wildcard <paramref name="query"/>, the (Start, Length) ranges of its literal segments
    /// as they appear in <paramref name="text"/>. Empty if the query doesn't actually match the text.</summary>
    private static IEnumerable<(int Start, int Length)> WildcardHighlightRanges(string text, string query, bool caseSensitive)
    {
        var match = GetWildcardHighlightRegex(query, caseSensitive).Match(text);
        if (!match.Success)
            yield break;

        for (int i = 1; i < match.Groups.Count; i++)
        {
            var group = match.Groups[i];
            if (group.Success && group.Length > 0)
                yield return (group.Index, group.Length);
        }
    }

    /// <summary>
    /// Where <paramref name="query"/> matched in <paramref name="text"/>, as (Start, Length) ranges to highlight:
    /// every occurrence of a plain query, or each literal segment of a wildcard query at its matched position.
    /// </summary>
    public static IReadOnlyList<(int Start, int Length)> HighlightRanges(string? text, string? query, bool caseSensitive)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query))
            return [];

        if (PathHelper.ContainsWildcard(query))
            return [.. WildcardHighlightRanges(text, query, caseSensitive)];

        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        List<(int Start, int Length)> ranges = [];

        for (var i = 0; (i = text.IndexOf(query, i, comparison)) >= 0; i += query.Length)
            ranges.Add((i, query.Length));

        return ranges;
    }
}
