using System.Text.RegularExpressions;

namespace CodeNova.Core.Web;

/// <summary>Class names defined in stylesheets (for completion in <c>class="…"</c>) and the attribute context check.</summary>
public static partial class CssClasses
{
    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"url\([^)]*\)|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'")]
    private static partial Regex StringsAndUrls();

    // .name – Tailwind style escapes (\:, \/, \.) included; names may not start with a digit.
    [GeneratedRegex(@"\.(-?[_a-zA-Z](?:\\.|[_a-zA-Z0-9-])*)")]
    private static partial Regex ClassSelector();

    /// <summary>All class names used in selectors of a stylesheet (declarations like <c>.5em</c> do not count; @media nesting works).</summary>
    public static IEnumerable<string> Extract(string css)
    {
        var text = Comments().Replace(css, " ");
        text = StringsAndUrls().Replace(text, " ");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var segmentStart = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '{')
            {
                // Text since the last block boundary is a selector (or an at-rule prelude).
                foreach (Match m in ClassSelector().Matches(text[segmentStart..i]))
                {
                    var name = m.Groups[1].Value.Replace("\\", "", StringComparison.Ordinal);
                    if (seen.Add(name)) yield return name;
                }

                segmentStart = i + 1;
            }
            else if (c is '}' or ';')
            {
                segmentStart = i + 1;
            }
        }
    }

    /// <summary>
    /// When the caret is inside <c>class="…"</c> (or className="…"), returns the partial class name typed so far;
    /// otherwise null.
    /// </summary>
    public static string? PartialInClassAttribute(string lineBeforeCaret)
    {
        var quote = lineBeforeCaret.LastIndexOfAny(['"', '\'']);
        if (quote < 0) return null;
        var before = lineBeforeCaret[..quote].TrimEnd();
        if (!before.EndsWith('=')) return null;
        var attr = before[..^1].TrimEnd();
        if (!(attr.EndsWith("class", StringComparison.OrdinalIgnoreCase) || attr.EndsWith("className", StringComparison.Ordinal) || attr.EndsWith(":class", StringComparison.Ordinal)))
            return null;
        // The quote must be the opening one: an even number of quotes of this kind before it on the line.
        var q = lineBeforeCaret[quote];
        if (lineBeforeCaret[..quote].Count(c => c == q) % 2 != 0) return null;
        var value = lineBeforeCaret[(quote + 1)..];
        var lastSpace = value.LastIndexOf(' ');
        return lastSpace < 0 ? value : value[(lastSpace + 1)..];
    }
}
