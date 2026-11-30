using System.Text;

namespace CodeNova.Core.Text;

public enum LineEnding
{
    CrLf,
    Lf,
    Cr
}

/// <summary>Detection and conversion of line endings (Windows CRLF, Unix LF, classic Mac CR).</summary>
public static class LineEndings
{
    public static LineEnding Platform => OperatingSystem.IsWindows() ? LineEnding.CrLf : LineEnding.Lf;

    public static string Text(LineEnding ending) => ending switch
    {
        LineEnding.CrLf => "\r\n",
        LineEnding.Cr => "\r",
        _ => "\n"
    };

    public static string Label(LineEnding ending) => ending switch
    {
        LineEnding.CrLf => "CRLF",
        LineEnding.Cr => "CR",
        _ => "LF"
    };

    public static LineEnding Parse(string? value, LineEnding fallback) => value?.ToUpperInvariant() switch
    {
        "CRLF" => LineEnding.CrLf,
        "LF" => LineEnding.Lf,
        "CR" => LineEnding.Cr,
        _ => fallback
    };

    /// <summary>Most frequent line ending; <paramref name="mixed"/> when more than one kind occurs. Text without line breaks gets <paramref name="fallback"/>.</summary>
    public static LineEnding Detect(ReadOnlySpan<char> text, LineEnding fallback, out bool mixed)
    {
        int crlf = 0, lf = 0, cr = 0;
        var i = 0;
        while (true)
        {
            var next = text[i..].IndexOfAny('\r', '\n');
            if (next < 0) break;
            i += next;
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    crlf++;
                    i += 2;
                }
                else
                {
                    cr++;
                    i++;
                }
            }
            else
            {
                lf++;
                i++;
            }
        }

        var kinds = (crlf > 0 ? 1 : 0) + (lf > 0 ? 1 : 0) + (cr > 0 ? 1 : 0);
        mixed = kinds > 1;
        if (kinds == 0) return fallback;
        if (crlf >= lf && crlf >= cr) return LineEnding.CrLf;
        return lf >= cr ? LineEnding.Lf : LineEnding.Cr;
    }

    /// <summary>Replaces every line break with <paramref name="target"/>.</summary>
    public static string Normalize(string text, LineEnding target)
    {
        var eol = Text(target);
        var sb = new StringBuilder(text.Length + 64);
        var span = text.AsSpan();
        var i = 0;
        while (i < span.Length)
        {
            var next = span[i..].IndexOfAny('\r', '\n');
            if (next < 0)
            {
                sb.Append(span[i..]);
                break;
            }

            sb.Append(span.Slice(i, next)).Append(eol);
            i += next;
            i += span[i] == '\r' && i + 1 < span.Length && span[i + 1] == '\n' ? 2 : 1;
        }

        return sb.ToString();
    }
}
