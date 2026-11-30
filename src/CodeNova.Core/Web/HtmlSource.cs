using System.Text;

namespace CodeNova.Core.Web;

/// <summary>
/// Marks every start tag of an HTML file with its source position (<c>data-cn-pos="line:column"</c>), so Alt+click in
/// the live preview can open the element's source. Comments, doctype, processing instructions and the content of
/// script / style / textarea / title stay untouched.
/// </summary>
public static class HtmlSource
{
    public const string Attribute = "data-cn-pos";

    private static readonly string[] RawText = ["script", "style", "textarea", "title"];

    public static string Annotate(string html)
    {
        var sb = new StringBuilder(html.Length + html.Length / 8);
        var line = 1;
        var lineStart = 0;
        var i = 0;
        var copied = 0;
        while (i < html.Length)
        {
            var c = html[i];
            if (c == '\n')
            {
                line++;
                lineStart = i + 1;
                i++;
                continue;
            }

            if (c != '<' || i + 1 >= html.Length)
            {
                i++;
                continue;
            }

            if (html.AsSpan(i).StartsWith("<!--"))
            {
                var end = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                var stop = end < 0 ? html.Length : end + 3;
                Advance(html, ref i, stop, ref line, ref lineStart);
                continue;
            }

            var next = html[i + 1];
            if (!char.IsAsciiLetter(next))
            {
                i++;
                continue;
            }

            // Tag name
            var nameStart = i + 1;
            var k = nameStart;
            while (k < html.Length && (char.IsAsciiLetterOrDigit(html[k]) || html[k] is '-' or ':' or '.')) k++;
            var name = html[nameStart..k];
            var column = i - lineStart + 1;
            sb.Append(html, copied, k - copied).Append(' ').Append(Attribute).Append("=\"").Append(line).Append(':').Append(column).Append('"');
            copied = k;

            // Skip to the end of the tag (quotes may contain '>').
            var quote = '\0';
            while (k < html.Length)
            {
                var ch = html[k];
                if (ch == '\n')
                {
                    line++;
                    lineStart = k + 1;
                }

                if (quote != '\0')
                {
                    if (ch == quote) quote = '\0';
                }
                else if (ch is '"' or '\'') quote = ch;
                else if (ch == '>') break;

                k++;
            }

            i = Math.Min(html.Length, k + 1);
            if (RawText.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                var close = html.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                Advance(html, ref i, close < 0 ? html.Length : close, ref line, ref lineStart);
            }
        }

        sb.Append(html, copied, html.Length - copied);
        return sb.ToString();
    }

    private static void Advance(string html, ref int i, int stop, ref int line, ref int lineStart)
    {
        for (; i < stop; i++)
        {
            if (html[i] != '\n') continue;
            line++;
            lineStart = i + 1;
        }
    }
}
