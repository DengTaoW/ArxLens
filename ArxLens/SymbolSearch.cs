using System.Text;
using System.Text.RegularExpressions;
using static ArxLens.SdkIndex;

namespace ArxLens;

internal static partial class SymbolSearch
{
    private const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;

    [GeneratedRegex(@"\s*(?:::|->|\.)\s*")]
    private static partial Regex Separator();

    [GeneratedRegex(@"(?<![\w:])(?:::)?(?:[A-Za-z_]\w*::)*~?[A-Za-z_]\w*$")]
    private static partial Regex TrailingSymbol();

    public static string Normalize(string input)
    {
        string text = input.Trim().TrimEnd(';').TrimEnd();
        if (text.Contains(':') || text.Contains('.') || text.Contains("->"))
            text = Separator().Replace(text, "::");
        int open = text.IndexOf('(');
        if (open >= 0)
        {
            string prefix = text[..open].TrimEnd();
            var match = TrailingSymbol().Match(prefix);
            if (!match.Success) return "";
            text = match.Value;
        }
        return text.StartsWith("::", StringComparison.Ordinal) ? text[2..] : text;
    }

    public static string Initials(string name)
    {
        var result = new StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (!char.IsAsciiLetterOrDigit(c)) continue;
            if (i == 0 || !char.IsAsciiLetterOrDigit(name[i-1]) || char.IsAsciiLetterUpper(c))
                result.Append(c);
        }
        return result.ToString();
    }

    // Input is already ordered by length and ordinal spelling. Stable buckets preserve
    // that tie-breaker without sorting the entire result set on every keystroke.
    public static IEnumerable<SymbolGroup> Find(SymbolGroup[] symbols, string input, bool exact)
    {
        string query = Normalize(input);
        if (query.Length == 0) yield break;
        string[] terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        bool acronym = query.Length >= 3 && query.All(char.IsAsciiLetterUpper);
        var buckets = new List<SymbolGroup>?[30];
        foreach (var group in symbols)
        {
            int rank = Rank(group, query, terms, acronym, exact);
            if (rank < 0) continue;
            int bucket = rank * 3 + group.SourceRank;
            (buckets[bucket] ??= []).Add(group);
        }
        foreach (var bucket in buckets)
            if (bucket != null)
                foreach (var group in bucket) yield return group;
    }

    private static int Rank(SymbolGroup group,string query,string[] terms,bool acronym,bool exact)
    {
        string name = group.Name;
        if (name.Equals(query, IgnoreCase)) return name == query ? 0 : 1;
        if (exact) return -1;
        if (terms.Length > 1)
        {
            int offset = 0;
            int rank = 2;
            foreach (var term in terms)
            {
                int pos = name.IndexOf(term, offset, IgnoreCase);
                if (pos < 0) return -1;
                if (pos != 0 && name[pos-1] != ':') rank = 5;
                offset = pos + term.Length;
            }
            return offset == name.Length ? rank : rank + 1;
        }
        var leaf = name.AsSpan(group.MemberOffset);
        if (group.MemberOffset > 0 && leaf.Equals(query, IgnoreCase)) return 2;
        if (acronym && group.Abbreviation == query) return 3;
        if (name.StartsWith(query, IgnoreCase))
        {
            if (group.MemberOffset == 0 || query.Contains(':')) return 4;
            return 7;
        }
        if (group.MemberOffset > 0 && leaf.StartsWith(query, IgnoreCase)) return 5;
        int position = name.IndexOf(query, IgnoreCase);
        if (position >= 0)
        {
            if (group.MemberOffset == 0 || position >= group.MemberOffset) return 6;
            return 8;
        }
        return acronym && group.Abbreviation.StartsWith(query, StringComparison.Ordinal) ? 9 : -1;
    }
}


