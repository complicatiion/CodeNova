using System.Text;

namespace CodeNova.Core.Text;

/// <summary>A tab stop of an expanded snippet (offsets relative to the start of the inserted text).</summary>
public sealed record TabStop(int Index, int Offset, int Length);

/// <summary>Expanded snippet: text to insert and the tab stops in jump order ($1, $2 … and $0 last).</summary>
public sealed record SnippetExpansion(string Text, IReadOnlyList<TabStop> Stops)
{
    /// <summary>Further occurrences of a tab stop ($1 … $1): they repeat what is typed in the first one.</summary>
    public IReadOnlyList<TabStop> Mirrors { get; init; } = [];
}

/// <summary>A snippet that can be offered in the completion list.</summary>
public sealed record SnippetDefinition(string Name, string Prefix, string Body, string? Description);

/// <summary>
/// VS Code / TextMate snippet syntax: <c>$1</c>, <c>${1:default}</c> (nested), <c>${1|a,b|}</c>, <c>$0</c>,
/// variables (<c>$TM_FILENAME</c>, <c>${CURRENT_YEAR}</c> …) and escapes (<c>\$</c>, <c>\}</c>, <c>\\</c>).
/// </summary>
public static class Snippets
{
    /// <param name="body">Snippet body (lines joined with \n).</param>
    /// <param name="variables">Value of a variable name, null when unknown (the default text is used).</param>
    /// <param name="indent">Indentation of the line the snippet is inserted on – added to every following line.</param>
    /// <param name="tab">Text for one "\t" of the body (spaces or a tab).</param>
    /// <param name="newLine">Line break of the document.</param>
    public static SnippetExpansion Expand(string body, Func<string, string?>? variables = null, string indent = "", string tab = "\t", string newLine = "\n")
    {
        var sb = new StringBuilder();
        var stops = new List<TabStop>();
        var pos = 0;
        Parse(body, ref pos, sb, stops, variables, '\0');

        // Indentation of following lines, leading tabs → indentation unit, \n → document line break.
        var text = sb.ToString();
        var map = new int[text.Length + 1];
        var outText = new StringBuilder(text.Length + 16);
        var atLineStart = true;
        for (var k = 0; k < text.Length; k++)
        {
            map[k] = outText.Length;
            var ch = text[k];
            if (ch == '\n')
            {
                outText.Append(newLine).Append(indent);
                atLineStart = true;
                continue;
            }

            if (ch == '\t' && atLineStart)
            {
                outText.Append(tab);
                continue;
            }

            atLineStart = false;
            outText.Append(ch);
        }

        map[text.Length] = outText.Length;
        int Map(int offset) => map[Math.Clamp(offset, 0, text.Length)];

        var mapped = stops.Select(st => st with { Offset = Map(st.Offset), Length = Map(st.Offset + st.Length) - Map(st.Offset) }).ToList();
        // Jump order: 1, 2, … then 0 (end); without $0 the end of the snippet is the final stop.
        var ordered = mapped.Where(s => s.Index > 0).GroupBy(s => s.Index).OrderBy(g => g.Key).Select(g => g.First()).ToList();
        var zero = mapped.FirstOrDefault(s => s.Index == 0) ?? new TabStop(0, outText.Length, 0);
        ordered.Add(zero);
        var mirrors = mapped.Where(s => s.Index > 0 && !ordered.Contains(s)).ToList();
        return new SnippetExpansion(outText.ToString(), ordered) { Mirrors = mirrors };
    }

    private static void Parse(string s, ref int i, StringBuilder sb, List<TabStop> stops, Func<string, string?>? variables, char terminator)
    {
        while (i < s.Length)
        {
            var c = s[i];
            if (terminator != '\0' && c == terminator) return;
            if (c == '\\' && i + 1 < s.Length && s[i + 1] is '$' or '}' or '\\' or ',' or '|')
            {
                sb.Append(s[i + 1]);
                i += 2;
                continue;
            }

            if (c != '$' || i + 1 >= s.Length)
            {
                sb.Append(c);
                i++;
                continue;
            }

            var next = s[i + 1];
            if (char.IsAsciiDigit(next))
            {
                // $1
                i++;
                var n = ReadNumber(s, ref i);
                // A mirror shows the default of the first occurrence.
                var first = stops.FirstOrDefault(st => st.Index == n);
                var mirrorText = first is { Length: > 0 } ? sb.ToString(first.Offset, first.Length) : "";
                stops.Add(new TabStop(n, sb.Length, mirrorText.Length));
                sb.Append(mirrorText);
                continue;
            }

            if (next == '{')
            {
                i += 2;
                if (i < s.Length && char.IsAsciiDigit(s[i]))
                {
                    var n = ReadNumber(s, ref i);
                    var start = sb.Length;
                    if (i < s.Length && s[i] == ':')
                    {
                        i++;
                        Parse(s, ref i, sb, stops, variables, '}');
                    }
                    else if (i < s.Length && s[i] == '|')
                    {
                        // Choice: first option
                        i++;
                        var end = s.IndexOf("|}", i, StringComparison.Ordinal);
                        if (end < 0) end = s.Length;
                        var choice = s[i..end].Split(',')[0];
                        sb.Append(choice.Replace("\\,", ",", StringComparison.Ordinal));
                        i = Math.Min(s.Length, end + 1);
                    }

                    stops.Add(new TabStop(n, start, sb.Length - start));
                    if (i < s.Length && s[i] == '}') i++;
                    continue;
                }

                // ${VAR} / ${VAR:default}
                var nameStart = i;
                while (i < s.Length && (char.IsAsciiLetterOrDigit(s[i]) || s[i] == '_')) i++;
                var name = s[nameStart..i];
                var value = variables?.Invoke(name);
                if (i < s.Length && s[i] == ':')
                {
                    i++;
                    var inner = new StringBuilder();
                    var innerStops = new List<TabStop>();
                    Parse(s, ref i, inner, innerStops, variables, '}');
                    if (value is null)
                    {
                        foreach (var st in innerStops) stops.Add(st with { Offset = st.Offset + sb.Length });
                        sb.Append(inner);
                    }
                }

                if (value is not null) sb.Append(value);
                if (i < s.Length && s[i] == '}') i++;
                continue;
            }

            if (char.IsAsciiLetter(next) || next == '_')
            {
                // $VAR
                i++;
                var nameStart = i;
                while (i < s.Length && (char.IsAsciiLetterOrDigit(s[i]) || s[i] == '_')) i++;
                var name = s[nameStart..i];
                sb.Append(variables?.Invoke(name) ?? "");
                continue;
            }

            sb.Append(c);
            i++;
        }
    }

    private static int ReadNumber(string s, ref int i)
    {
        var start = i;
        while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        return int.Parse(s.AsSpan(start, i - start), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Standard snippet variables for a file.</summary>
    /// <summary>
    /// Reads a VS Code snippet file: <c>{ "Name": { "prefix": "for" | ["a","b"], "body": "…" | ["line", …], "description": "…" } }</c>.
    /// Comments and trailing commas are allowed; broken entries are skipped.
    /// </summary>
    public static List<SnippetDefinition> ParseFile(string json)
    {
        var result = new List<SnippetDefinition>();
        System.Text.Json.JsonDocument doc;
        try
        {
            doc = System.Text.Json.JsonDocument.Parse(json, new System.Text.Json.JsonDocumentOptions
            {
                CommentHandling = System.Text.Json.JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
        }
        catch (System.Text.Json.JsonException)
        {
            return result;
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return result;
            foreach (var entry in doc.RootElement.EnumerateObject())
            {
                var v = entry.Value;
                if (v.ValueKind != System.Text.Json.JsonValueKind.Object || !v.TryGetProperty("prefix", out var prefix) || !v.TryGetProperty("body", out var body)) continue;
                var text = body.ValueKind == System.Text.Json.JsonValueKind.Array
                    ? string.Join("\n", body.EnumerateArray().Select(x => x.GetString() ?? ""))
                    : body.GetString() ?? "";
                var description = v.TryGetProperty("description", out var d) && d.ValueKind == System.Text.Json.JsonValueKind.String ? d.GetString() : null;
                IEnumerable<string?> prefixes = prefix.ValueKind == System.Text.Json.JsonValueKind.Array
                    ? prefix.EnumerateArray().Select(x => x.GetString())
                    : [prefix.GetString()];
                foreach (var pr in prefixes)
                {
                    if (!string.IsNullOrWhiteSpace(pr)) result.Add(new SnippetDefinition(entry.Name, pr, text, description));
                }
            }
        }

        return result;
    }

    public static Func<string, string?> Variables(string? filePath, string? selectedText = null, string? workspace = null) => name =>
    {
        var now = DateTime.Now;
        return name switch
        {
            "TM_FILENAME" => filePath is null ? null : Path.GetFileName(filePath),
            "TM_FILENAME_BASE" => filePath is null ? null : Path.GetFileNameWithoutExtension(filePath),
            "TM_DIRECTORY" => filePath is null ? null : Path.GetDirectoryName(filePath),
            "TM_FILEPATH" => filePath,
            "TM_SELECTED_TEXT" or "SELECTION" => selectedText ?? "",
            "WORKSPACE_NAME" => workspace is null ? null : Path.GetFileName(workspace.TrimEnd('\\', '/')),
            "CURRENT_YEAR" => now.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "CURRENT_MONTH" => now.Month.ToString("00", System.Globalization.CultureInfo.InvariantCulture),
            "CURRENT_DATE" => now.Day.ToString("00", System.Globalization.CultureInfo.InvariantCulture),
            "CURRENT_HOUR" => now.Hour.ToString("00", System.Globalization.CultureInfo.InvariantCulture),
            "CURRENT_MINUTE" => now.Minute.ToString("00", System.Globalization.CultureInfo.InvariantCulture),
            "UUID" => Guid.NewGuid().ToString(),
            _ => null
        };
    };
}
