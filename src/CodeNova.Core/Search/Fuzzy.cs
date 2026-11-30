namespace CodeNova.Core.Search;

/// <summary>Fuzzy matching for quick open and the command palette: higher score = better, -1 = no match.</summary>
public static class Fuzzy
{
    /// <param name="candidate">Text to rank, e.g. "src/app/main.ts".</param>
    /// <param name="query">Typed text; "/" and "\" are treated alike, spaces separate words that must all match.</param>
    public static int Score(string candidate, string query)
    {
        query = query.Trim();
        if (query.Length == 0) return 0;
        var total = 0;
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var s = ScoreWord(candidate.Replace('\\', '/'), word.Replace('\\', '/'));
            if (s < 0) return -1;
            total += s;
        }

        return total;
    }

    private static int ScoreWord(string candidate, string word)
    {
        var slash = candidate.LastIndexOf('/');
        var name = slash < 0 ? candidate : candidate[(slash + 1)..];
        if (name.Equals(word, StringComparison.OrdinalIgnoreCase)) return 1000;
        if (name.StartsWith(word, StringComparison.OrdinalIgnoreCase)) return 800 - name.Length;
        var inName = name.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        if (inName >= 0) return 600 - inName - name.Length;
        var inPath = candidate.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        if (inPath >= 0) return 400 - inPath / 4 - candidate.Length / 8;

        // Characters in order ("mwvm" → MainWindowViewModel); bonus for word starts and consecutive hits.
        var score = 200;
        var ci = 0;
        var last = -2;
        foreach (var qc in word)
        {
            var found = -1;
            for (var k = ci; k < candidate.Length; k++)
            {
                if (char.ToLowerInvariant(candidate[k]) == char.ToLowerInvariant(qc))
                {
                    found = k;
                    break;
                }
            }

            if (found < 0) return -1;
            var start = found == 0 || candidate[found - 1] is '/' or '.' or '_' or '-' or ' ' || char.IsUpper(candidate[found]) && !char.IsUpper(candidate[found - 1]);
            score += (found == last + 1 ? 6 : 0) + (start ? 8 : 0) - Math.Min(10, found - ci);
            last = found;
            ci = found + 1;
        }

        return Math.Max(1, score - candidate.Length / 8);
    }
}
