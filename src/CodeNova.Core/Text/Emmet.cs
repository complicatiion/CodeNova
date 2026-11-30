using System.Text;

namespace CodeNova.Core.Text;

/// <summary>Result of an Emmet expansion; <see cref="Caret"/> is the first place to type (empty attribute or tag content).</summary>
public sealed record EmmetResult(string Text, int Caret);

/// <summary>
/// HTML Emmet subset: elements, <c>#id</c>, <c>.class</c>, <c>[attr=value]</c>, <c>{text}</c>, children <c>&gt;</c>,
/// siblings <c>+</c>, climb up <c>^</c>, repeat <c>*n</c>, numbering <c>$</c> / <c>$$</c>, groups <c>( )</c> and <c>!</c>
/// (HTML5 page). Example: <c>ul.nav&gt;li.item$*3&gt;a{Link $}</c>.
/// </summary>
public static class Emmet
{
    private sealed class Node
    {
        public string Tag = "div";
        public string? Id;
        public List<string> Classes = [];
        public List<(string Name, string? Value)> Attributes = [];
        public string? Text;
        public List<Node> Children = [];
        public bool IsGroup;
    }

    private static readonly HashSet<string> Void = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr"
    };

    private static readonly HashSet<string> Inline = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "abbr", "b", "br", "code", "em", "i", "img", "input", "kbd", "label", "mark", "small", "span", "strong", "sub", "sup", "u"
    };

    /// <summary>HTML tags (a plain word only expands when it is one of these).</summary>
    public static readonly HashSet<string> KnownTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "abbr", "address", "article", "aside", "audio", "b", "blockquote", "body", "br", "button", "canvas", "caption", "code", "col",
        "colgroup", "dd", "details", "dialog", "div", "dl", "dt", "em", "fieldset", "figcaption", "figure", "footer", "form", "h1", "h2", "h3",
        "h4", "h5", "h6", "head", "header", "hr", "html", "i", "iframe", "img", "input", "label", "legend", "li", "link", "main", "mark", "meta",
        "nav", "noscript", "ol", "optgroup", "option", "output", "p", "picture", "pre", "progress", "section", "select", "small", "source",
        "span", "strong", "style", "sub", "summary", "sup", "svg", "table", "tbody", "td", "template", "textarea", "tfoot", "th", "thead",
        "time", "title", "tr", "u", "ul", "video", "script"
    };

    private static readonly Dictionary<string, (string Name, string Value)[]> DefaultAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["a"] = [("href", "")],
        ["img"] = [("src", ""), ("alt", "")],
        ["link"] = [("rel", "stylesheet"), ("href", "")],
        ["script"] = [("src", "")],
        ["input"] = [("type", "text"), ("name", "")],
        ["label"] = [("for", "")],
        ["form"] = [("action", "")],
        ["iframe"] = [("src", "")],
        ["source"] = [("src", "")]
    };

    /// <summary>Characters an abbreviation can consist of (used to find it left of the caret).</summary>
    public static bool IsAbbreviationChar(char c) => char.IsLetterOrDigit(c) || c is '.' or '#' or '>' or '+' or '^' or '*' or '$' or '-' or '_' or ':' or '!' or '(' or ')' or '@';

    /// <summary>The abbreviation that ends at <paramref name="caret"/> in <paramref name="line"/> (text in {} and [] may contain spaces).</summary>
    public static string? AbbreviationBefore(string line, int caret)
    {
        var i = caret - 1;
        var braces = 0;
        var brackets = 0;
        while (i >= 0)
        {
            var c = line[i];
            if (c == '}') braces++;
            else if (c == '{') braces--;
            else if (c == ']') brackets++;
            else if (c == '[') brackets--;
            else if (braces == 0 && brackets == 0 && !IsAbbreviationChar(c)) break;
            if (braces < 0 || brackets < 0) return null;
            i--;
        }

        var abbr = line.Substring(i + 1, caret - i - 1);
        return abbr.Length == 0 ? null : abbr;
    }

    /// <summary>True when the abbreviation is worth expanding (operators, or a known tag name).</summary>
    public static bool LooksLikeAbbreviation(string abbr) =>
        abbr == "!" || abbr.IndexOfAny(['.', '#', '>', '+', '*', '[', '{', '^', '(']) >= 0 || KnownTags.Contains(abbr);

    public static EmmetResult? Expand(string abbreviation, string indentUnit = "  ", string baseIndent = "", string newLine = "\n")
    {
        if (abbreviation == "!") return Page(indentUnit, baseIndent, newLine);
        var pos = 0;
        List<Node> roots;
        try
        {
            roots = ParseSequence(abbreviation, ref pos);
        }
        catch (FormatException)
        {
            return null;
        }

        if (pos != abbreviation.Length || roots.Count == 0) return null;
        foreach (var r in roots) Number(r, 1); // leftover $ outside repeats → 1
        var sb = new StringBuilder();
        var caret = -1;
        var first = true;
        foreach (var n in Flatten(roots))
        {
            if (!first) sb.Append(newLine).Append(baseIndent);
            Render(n, 0, sb, indentUnit, baseIndent, newLine, ref caret);
            first = false;
        }

        return new EmmetResult(sb.ToString(), caret < 0 ? sb.Length : caret);
    }

    private static IEnumerable<Node> Flatten(IEnumerable<Node> nodes)
    {
        foreach (var n in nodes)
        {
            if (n.IsGroup)
            {
                foreach (var c in Flatten(n.Children)) yield return c;
            }
            else
            {
                yield return n;
            }
        }
    }

    // sequence := item (('+' | '>' | '^') item)*
    private static List<Node> ParseSequence(string s, ref int i)
    {
        var root = new List<Node>();
        var context = root;
        var stack = new Stack<List<Node>>();
        var repeats = new List<List<Node>>();
        List<Node>? last = null;
        while (i < s.Length && s[i] != ')')
        {
            var items = ParseItem(s, ref i);
            context.AddRange(items);
            last = items;
            if (i >= s.Length || s[i] == ')') break;
            switch (s[i])
            {
                case '+':
                    i++;
                    break;
                case '>':
                    i++;
                    stack.Push(context);
                    // Children are parsed once below the last copy and copied to the others at the end.
                    if (items.Count > 1) repeats.Add(items);
                    context = Target(items[^1]).Children;
                    break;
                case '^':
                    while (i < s.Length && s[i] == '^')
                    {
                        i++;
                        if (stack.Count > 0) context = stack.Pop();
                    }

                    break;
                default:
                    throw new FormatException();
            }
        }

        _ = last;
        // li*3>a{Item $}: every copy gets the children, numbered with its own index.
        foreach (var group in Enumerable.Reverse(repeats))
        {
            var source = Target(group[^1]).Children.ToList();
            for (var k = 0; k < group.Count; k++)
            {
                var target = Target(group[k]);
                target.Children = source.Select(c => Number(Clone(c), k + 1)).ToList();
            }
        }

        return root;
    }

    /// <summary>For a group, children go below its last element.</summary>
    private static Node Target(Node n)
    {
        while (n.IsGroup && n.Children.Count > 0) n = n.Children[^1];
        return n;
    }

    private static Node Clone(Node n) => new()
    {
        Tag = n.Tag, Id = n.Id, Classes = [.. n.Classes], Attributes = [.. n.Attributes], Text = n.Text,
        Children = [.. n.Children.Select(Clone)], IsGroup = n.IsGroup
    };

    // item := ( '(' sequence ')' | element ) ('*' number)?
    private static List<Node> ParseItem(string s, ref int i)
    {
        Node node;
        if (i < s.Length && s[i] == '(')
        {
            i++;
            var inner = ParseSequence(s, ref i);
            if (i >= s.Length || s[i] != ')') throw new FormatException();
            i++;
            node = new Node { IsGroup = true, Children = inner };
        }
        else
        {
            node = ParseElement(s, ref i);
        }

        var count = 1;
        if (i < s.Length && s[i] == '*')
        {
            i++;
            var start = i;
            while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
            if (i == start || !int.TryParse(s.AsSpan(start, i - start), out count) || count is < 1 or > 500) throw new FormatException();
        }

        var list = new List<Node>();
        if (count == 1) list.Add(node);
        else for (var n = 1; n <= count; n++) list.Add(Number(Clone(node), n));
        return list;
    }

    private static Node ParseElement(string s, ref int i)
    {
        var node = new Node();
        var start = i;
        while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '-' or ':' or '_' or '$' or '@')) i++;
        var tag = s[start..i];
        var hasTag = tag.Length > 0;
        if (hasTag) node.Tag = tag;
        var any = hasTag;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '#')
            {
                i++;
                node.Id = ReadName(s, ref i);
            }
            else if (c == '.')
            {
                i++;
                node.Classes.Add(ReadName(s, ref i));
            }
            else if (c == '[')
            {
                i++;
                var end = s.IndexOf(']', i);
                if (end < 0) throw new FormatException();
                foreach (var part in SplitAttributes(s[i..end]))
                {
                    var eq = part.IndexOf('=');
                    node.Attributes.Add(eq < 0 ? (part, null) : (part[..eq], part[(eq + 1)..].Trim('"', '\'')));
                }

                i = end + 1;
            }
            else if (c == '{')
            {
                i++;
                var end = s.IndexOf('}', i);
                if (end < 0) throw new FormatException();
                node.Text = s[i..end];
                i = end + 1;
            }
            else
            {
                break;
            }

            any = true;
        }

        if (!any) throw new FormatException();
        // Implicit tags inside lists and tables
        if (!hasTag) node.Tag = "div";
        return node;
    }

    private static IEnumerable<string> SplitAttributes(string s)
    {
        var sb = new StringBuilder();
        var quote = '\0';
        foreach (var c in s)
        {
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                sb.Append(c);
            }
            else if (c is '"' or '\'')
            {
                quote = c;
                sb.Append(c);
            }
            else if (c == ' ')
            {
                if (sb.Length > 0) yield return sb.ToString();
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }

        if (sb.Length > 0) yield return sb.ToString();
    }

    private static string ReadName(string s, ref int i)
    {
        var start = i;
        while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '-' or '_' or '$' or ':' or '@')) i++;
        if (i == start) throw new FormatException();
        return s[start..i];
    }

    /// <summary>Replaces $, $$ … with the 1-based number (zero padded) in names, classes, attributes and text.</summary>
    private static Node Number(Node n, int number)
    {
        string R(string v)
        {
            if (!v.Contains('$')) return v;
            var sb = new StringBuilder();
            for (var k = 0; k < v.Length; k++)
            {
                if (v[k] != '$')
                {
                    sb.Append(v[k]);
                    continue;
                }

                var len = 0;
                while (k < v.Length && v[k] == '$')
                {
                    len++;
                    k++;
                }

                k--;
                sb.Append(number.ToString(new string('0', len), System.Globalization.CultureInfo.InvariantCulture));
            }

            return sb.ToString();
        }

        n.Tag = R(n.Tag);
        if (n.Id is not null) n.Id = R(n.Id);
        n.Classes = n.Classes.Select(R).ToList();
        n.Attributes = n.Attributes.Select(a => (R(a.Name), a.Value is null ? null : R(a.Value))).ToList();
        if (n.Text is not null) n.Text = R(n.Text);
        foreach (var c in n.Children) Number(c, number);
        return n;
    }

    private static void Render(Node n, int depth, StringBuilder sb, string unit, string baseIndent, string nl, ref int caret)
    {
        sb.Append('<').Append(n.Tag);
        if (n.Id is not null) sb.Append(" id=\"").Append(n.Id).Append('"');
        if (n.Classes.Count > 0) sb.Append(" class=\"").Append(string.Join(' ', n.Classes)).Append('"');
        var attrs = n.Attributes.ToList();
        if (DefaultAttributes.TryGetValue(n.Tag, out var defaults))
        {
            foreach (var d in defaults)
            {
                if (!attrs.Any(a => a.Name.Equals(d.Name, StringComparison.OrdinalIgnoreCase))) attrs.Add((d.Name, d.Value));
            }
        }

        foreach (var (name, value) in attrs)
        {
            sb.Append(' ').Append(name).Append("=\"");
            if (string.IsNullOrEmpty(value) && caret < 0) caret = sb.Length;
            sb.Append(value).Append('"');
        }

        sb.Append('>');
        if (Void.Contains(n.Tag)) return;

        var children = Flatten(n.Children).ToList();
        if (children.Count > 0 && children.Count <= 3 && children.All(c => Inline.Contains(c.Tag) && c.Children.Count == 0))
        {
            // <li><a href="">Link</a></li> stays on one line
            if (n.Text is not null) sb.Append(n.Text);
            foreach (var c in children) Render(c, depth + 1, sb, unit, baseIndent, nl, ref caret);
        }
        else if (children.Count == 0)
        {
            if (n.Text is not null) sb.Append(n.Text);
            else if (caret < 0) caret = sb.Length;
        }
        else
        {
            if (n.Text is not null) sb.Append(n.Text);
            foreach (var c in children)
            {
                sb.Append(nl).Append(baseIndent);
                for (var d = 0; d <= depth; d++) sb.Append(unit);
                Render(c, depth + 1, sb, unit, baseIndent, nl, ref caret);
            }

            sb.Append(nl).Append(baseIndent);
            for (var d = 0; d < depth; d++) sb.Append(unit);
        }

        sb.Append("</").Append(n.Tag).Append('>');
    }

    private static EmmetResult Page(string unit, string baseIndent, string nl)
    {
        string L(int depth, string text) => baseIndent + string.Concat(Enumerable.Repeat(unit, depth)) + text;
        var lines = new List<string>
        {
            "<!DOCTYPE html>",
            L(0, "<html lang=\"en\">"),
            L(0, "<head>"),
            L(1, "<meta charset=\"UTF-8\">"),
            L(1, "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\">"),
            L(1, "<title>Document</title>"),
            L(0, "</head>"),
            L(0, "<body>"),
            L(1, ""),
            L(0, "</body>"),
            L(0, "</html>")
        };
        var text = string.Join(nl, lines);
        var caret = text.IndexOf("<body>", StringComparison.Ordinal) + "<body>".Length + nl.Length + baseIndent.Length + unit.Length;
        return new EmmetResult(text, caret);
    }
}
