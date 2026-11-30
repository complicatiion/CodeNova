using System.Text.RegularExpressions;

namespace CodeNova.Core.Text;

/// <summary>A foldable range: from <see cref="Start"/> (end of the first line's visible part) to <see cref="End"/>.</summary>
public readonly record struct FoldRegion(int Start, int End, bool IsRegion = false);

/// <summary>Kind of folding a language uses.</summary>
public enum FoldingKind
{
    Braces,
    Indentation,
    Tags
}

/// <summary>
/// Folding ranges without a language server: braces <c>{ }</c> / <c>[ ]</c> (strings and comments skipped), indentation
/// (Python, GDScript, YAML) or tags (HTML, XML), plus region markers (<c>#region</c>, <c>// region</c>, <c>&lt;!-- #region --&gt;</c>).
/// Only ranges that span at least two lines are returned.
/// </summary>
public static partial class Folding
{
    public static FoldingKind KindFor(string languageId) => languageId.ToLowerInvariant() switch
    {
        "python" or "gdscript" or "yaml" or "coffeescript" or "pug" or "nim" or "fsharp" or "haskell" or "makefile" => FoldingKind.Indentation,
        "html" or "xml" or "xsl" or "vue" or "razor" or "aspnetcorerazor" or "php" or "svelte" or "axaml" or "xaml" => FoldingKind.Tags,
        _ => FoldingKind.Braces
    };

    public static List<FoldRegion> Compute(string text, FoldingKind kind, int tabSize = 4)
    {
        var result = kind switch
        {
            FoldingKind.Indentation => Indentation(text, tabSize),
            FoldingKind.Tags => Tags(text),
            _ => Braces(text)
        };
        result.AddRange(Regions(text));
        // Folds starting at the same place: keep the larger; sorted by start (AvaloniaEdit needs that).
        return result.GroupBy(f => f.Start).Select(g => g.MaxBy(f => f.End)).OrderBy(f => f.Start).ToList();
    }

    private static int LineEnd(string text, int offset)
    {
        var i = text.IndexOf('\n', offset);
        if (i < 0) return text.Length;
        return i > 0 && text[i - 1] == '\r' ? i - 1 : i;
    }

    private static bool SpansLines(string text, int start, int end) => text.IndexOf('\n', start, Math.Max(0, Math.Min(end, text.Length) - start)) >= 0;

    public static List<FoldRegion> Braces(string text)
    {
        var result = new List<FoldRegion>();
        var stack = new Stack<(char Open, int Offset)>();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            // Comments and strings are skipped (C-like syntax; good enough for JS, C#, CSS, JSON, Java, Go, Rust …).
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                i = text.IndexOf('\n', i);
                if (i < 0) break;
                continue;
            }

            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) break;
                if (SpansLines(text, i, end)) result.Add(new FoldRegion(i + 2, end));
                i = end + 2;
                continue;
            }

            if (c is '"' or '\'' or '`')
            {
                var q = c;
                i++;
                while (i < text.Length && text[i] != q)
                {
                    if (text[i] == '\\') i++;
                    else if (text[i] == '\n' && q != '`') break;
                    i++;
                }

                i++;
                continue;
            }

            if (c is '{' or '[')
            {
                stack.Push((c, i));
            }
            else if (c is '}' or ']' && stack.Count > 0)
            {
                var open = c == '}' ? '{' : '[';
                // Skip unbalanced openers of the other kind.
                while (stack.Count > 0 && stack.Peek().Open != open) stack.Pop();
                if (stack.Count > 0)
                {
                    var (_, at) = stack.Pop();
                    if (SpansLines(text, at, i)) result.Add(new FoldRegion(at + 1, i));
                }
            }

            i++;
        }

        return result;
    }

    public static List<FoldRegion> Indentation(string text, int tabSize = 4)
    {
        var lines = new List<(int Start, int End, int Indent, bool Blank)>();
        var pos = 0;
        while (pos <= text.Length)
        {
            var end = LineEnd(text, pos);
            var indent = 0;
            var k = pos;
            for (; k < end && text[k] is ' ' or '\t'; k++) indent += text[k] == '\t' ? tabSize - indent % tabSize : 1;
            lines.Add((pos, end, indent, k == end));
            var next = text.IndexOf('\n', pos);
            if (next < 0) break;
            pos = next + 1;
        }

        var result = new List<FoldRegion>();
        for (var l = 0; l < lines.Count; l++)
        {
            if (lines[l].Blank) continue;
            var indent = lines[l].Indent;
            var last = -1;
            for (var m = l + 1; m < lines.Count; m++)
            {
                if (lines[m].Blank) continue;
                if (lines[m].Indent <= indent) break;
                last = m;
            }

            if (last > l) result.Add(new FoldRegion(lines[l].End, lines[last].End));
        }

        return result;
    }

    [GeneratedRegex(@"<(/?)([A-Za-z][\w:.-]*)((?:[^>""']|""[^""]*""|'[^']*')*?)(/?)>|<!--[\s\S]*?-->", RegexOptions.CultureInvariant)]
    private static partial Regex Tag();

    private static readonly HashSet<string> VoidTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr", "!doctype"
    };

    public static List<FoldRegion> Tags(string text)
    {
        var result = new List<FoldRegion>();
        var stack = new List<(string Name, int AfterOpen)>();
        foreach (Match m in Tag().Matches(text))
        {
            if (m.Value.StartsWith("<!--", StringComparison.Ordinal))
            {
                if (SpansLines(text, m.Index, m.Index + m.Length)) result.Add(new FoldRegion(m.Index + 4, m.Index + m.Length - 3));
                continue;
            }

            var name = m.Groups[2].Value;
            var closing = m.Groups[1].Value == "/";
            var selfClosing = m.Groups[4].Value == "/";
            if (selfClosing || (!closing && VoidTags.Contains(name))) continue;
            if (!closing)
            {
                stack.Add((name, m.Index + m.Length));
                // Script and style content is not parsed for tags.
                if (name.Equals("script", StringComparison.OrdinalIgnoreCase) || name.Equals("style", StringComparison.OrdinalIgnoreCase))
                {
                    var close = text.IndexOf("</" + name, m.Index + m.Length, StringComparison.OrdinalIgnoreCase);
                    if (close < 0) break;
                    stack.RemoveAt(stack.Count - 1);
                    if (SpansLines(text, m.Index + m.Length, close)) result.Add(new FoldRegion(m.Index + m.Length, close));
                }

                continue;
            }

            for (var s = stack.Count - 1; s >= 0; s--)
            {
                if (!stack[s].Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                var start = stack[s].AfterOpen;
                stack.RemoveRange(s, stack.Count - s);
                if (SpansLines(text, start, m.Index)) result.Add(new FoldRegion(start, m.Index));
                break;
            }
        }

        return result;
    }

    [GeneratedRegex(@"^[ \t]*(?:#|//|--|;|<!--|/\*)[ \t]*#?(end)?region\b.*$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RegionMarker();

    public static List<FoldRegion> Regions(string text)
    {
        var result = new List<FoldRegion>();
        var stack = new Stack<int>();
        foreach (Match m in RegionMarker().Matches(text))
        {
            var lineEnd = m.Index + m.Length;
            if (lineEnd > 0 && lineEnd <= text.Length && text[lineEnd - 1] == '\r') lineEnd--;
            if (m.Groups[1].Success)
            {
                if (stack.Count > 0) result.Add(new FoldRegion(stack.Pop(), lineEnd, true));
            }
            else
            {
                stack.Push(lineEnd);
            }
        }

        return result;
    }
}
