namespace CodeNova.Core.Git;

public enum LineChangeKind
{
    Added,
    Modified,
    /// <summary>Lines were removed before <see cref="LineChange.Line"/> (shown as a small marker).</summary>
    Deleted
}

/// <summary>Changed lines of the current text (1-based line numbers of the new text).</summary>
public readonly record struct LineChange(LineChangeKind Kind, int Line, int Count);

/// <summary>Line diff for the gutter (Git changes against HEAD): common start and end are skipped, the rest is an LCS.</summary>
public static class LineDiff
{
    /// <summary>Above this many cells (old × new lines in the changed middle) the middle is marked as modified as a whole.</summary>
    public const long MaxCells = 4_000_000;

    public static string[] SplitLines(string text) => text.Replace("\r\n", "\n").Split('\n');

    public static List<LineChange> Compute(string oldText, string newText) => Compute(SplitLines(oldText), SplitLines(newText));

    public static List<LineChange> Compute(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var result = new List<LineChange>();
        var start = 0;
        while (start < a.Count && start < b.Count && a[start] == b[start]) start++;
        int endA = a.Count, endB = b.Count;
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1])
        {
            endA--;
            endB--;
        }

        var n = endA - start;
        var m = endB - start;
        if (n == 0 && m == 0) return result;
        if ((long)n * m > MaxCells)
        {
            Emit(result, start, n, m);
            return result;
        }

        // LCS table over the middle part.
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        for (var j = m - 1; j >= 0; j--)
            lcs[i, j] = a[start + i] == b[start + j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        int ia = 0, ib = 0;
        while (ia < n || ib < m)
        {
            if (ia < n && ib < m && a[start + ia] == b[start + ib])
            {
                ia++;
                ib++;
                continue;
            }

            // A run of differences: count removed and added lines until the next common line.
            int removed = 0, added = 0, beginB = ib;
            while (ia < n || ib < m)
            {
                if (ia < n && ib < m && a[start + ia] == b[start + ib]) break;
                if (ib < m && (ia >= n || lcs[ia, ib + 1] >= lcs[ia + 1, ib]))
                {
                    ib++;
                    added++;
                }
                else
                {
                    ia++;
                    removed++;
                }
            }

            Emit(result, start + beginB, removed, added);
        }

        return result;
    }

    private static void Emit(List<LineChange> result, int lineIndex, int removed, int added)
    {
        var line = lineIndex + 1;
        if (added == 0) result.Add(new LineChange(LineChangeKind.Deleted, line, 0));
        else if (removed == 0) result.Add(new LineChange(LineChangeKind.Added, line, added));
        else
        {
            var modified = Math.Min(removed, added);
            result.Add(new LineChange(LineChangeKind.Modified, line, modified));
            if (added > modified) result.Add(new LineChange(LineChangeKind.Added, line + modified, added - modified));
        }
    }
}
