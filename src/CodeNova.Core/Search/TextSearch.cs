using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using CodeNova.Core.Files;
using CodeNova.Core.Text;

namespace CodeNova.Core.Search;

public sealed record SearchOptions(string Pattern, bool MatchCase, bool WholeWord, bool UseRegex);

/// <summary>One hit: 1-based line and column, preview text of the line with the hit position inside the preview.</summary>
public sealed record LineMatch(int Line, int Column, int Length, string Preview, int PreviewStart, int Offset);

public sealed record FileMatches(string Path, string RelativePath, IReadOnlyList<LineMatch> Matches);

/// <summary>Regex building and "Find in files" (parallel per file, binary and oversized files are skipped).</summary>
public static class TextSearch
{
    public const int MaxMatchesPerFile = 1000;
    private const int PreviewWidth = 160;

    /// <summary>Builds the regex for the options; null with <paramref name="error"/> for an invalid pattern.</summary>
    public static Regex? BuildRegex(SearchOptions options, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(options.Pattern)) return null;
        var pattern = options.UseRegex ? options.Pattern : Regex.Escape(options.Pattern);
        if (options.WholeWord) pattern = @"(?<!\w)(?:" + pattern + @")(?!\w)";
        var flags = RegexOptions.Multiline | RegexOptions.CultureInvariant;
        if (!options.MatchCase) flags |= RegexOptions.IgnoreCase;
        try
        {
            return new Regex(pattern, flags, TimeSpan.FromSeconds(2));
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>All hits in a text (line-oriented: a hit is reported on the line where it starts).</summary>
    public static List<LineMatch> FindInText(string text, Regex regex, int max = MaxMatchesPerFile)
    {
        var result = new List<LineMatch>();
        var lineStarts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n' || (text[i] == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n'))) lineStarts.Add(i + 1);
        }

        try
        {
            foreach (Match m in regex.Matches(text))
            {
                if (m.Length == 0) continue;
                var lineIndex = lineStarts.BinarySearch(m.Index);
                if (lineIndex < 0) lineIndex = ~lineIndex - 1;
                var lineStart = lineStarts[lineIndex];
                var lineEnd = lineIndex + 1 < lineStarts.Count ? lineStarts[lineIndex + 1] : text.Length;
                var line = text[lineStart..lineEnd].TrimEnd('\r', '\n');
                var col = m.Index - lineStart;

                // Preview: the hit with some context, tabs as spaces, leading whitespace trimmed.
                var from = Math.Max(0, col - 40);
                var preview = line.Substring(from, Math.Min(line.Length - from, PreviewWidth));
                var trimmed = preview.TrimStart();
                var cut = preview.Length - trimmed.Length;
                var previewStart = Math.Max(0, col - from - cut);
                result.Add(new LineMatch(lineIndex + 1, col + 1, Math.Min(m.Length, Math.Max(0, line.Length - col)), trimmed.Replace('\t', ' '), previewStart, m.Index));
                if (result.Count >= max) break;
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // Catastrophic pattern: report what was found so far.
        }

        return result;
    }

    /// <summary>Files under <paramref name="root"/> that pass the filter (folders in the skip list are not entered).</summary>
    public static IEnumerable<string> EnumerateFiles(string root, PathFilter filter, CancellationToken ct)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            IEnumerable<string> files, dirs;
            try
            {
                files = Directory.EnumerateFiles(dir);
                dirs = Directory.EnumerateDirectories(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in SafeList(files))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (filter.Matches(rel)) yield return file;
            }

            foreach (var sub in SafeList(dirs).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(sub);
                if (filter.SkipFolder(name)) continue;
                try
                {
                    // Do not follow junctions / symlinks (endless loops, huge trees outside the project).
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                stack.Push(sub);
            }
        }
    }

    private static List<string> SafeList(IEnumerable<string> source)
    {
        var list = new List<string>();
        try
        {
            list.AddRange(source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return list;
    }

    /// <summary>Searches the files in parallel; results arrive as soon as a file is done.</summary>
    public static async IAsyncEnumerable<FileMatches> FindInFilesAsync(string root, Regex regex, PathFilter filter, long maxFileBytes,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var channel = Channel.CreateBounded<FileMatches>(new BoundedChannelOptions(256) { SingleReader = true });
        var producer = Task.Run(async () =>
        {
            try
            {
                await Parallel.ForEachAsync(EnumerateFiles(root, filter, ct), new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) },
                    async (file, token) =>
                    {
                        var hits = SearchFile(file, regex, maxFileBytes);
                        if (hits is { Count: > 0 })
                            await channel.Writer.WriteAsync(new FileMatches(file, Path.GetRelativePath(root, file), hits), token);
                    });
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                channel.Writer.TryComplete();
            }
        }, CancellationToken.None);

        await foreach (var item in channel.Reader.ReadAllAsync(ct)) yield return item;
        await producer;
    }

    private static List<LineMatch>? SearchFile(string file, Regex regex, long maxFileBytes)
    {
        try
        {
            var info = new FileInfo(file);
            if (info.Length == 0 || info.Length > maxFileBytes) return null;
            var loaded = TextFile.Load(file);
            return loaded.LooksBinary ? null : FindInText(loaded.Text, regex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Replaces every hit; with a literal search the replacement is literal too ($ has no meaning).</summary>
    public static string Replace(string text, Regex regex, string replacement, bool useRegex, out int count)
    {
        var n = 0;
        var result = useRegex
            ? regex.Replace(text, m =>
            {
                n++;
                return m.Result(replacement);
            })
            : regex.Replace(text, _ =>
            {
                n++;
                return replacement;
            });
        count = n;
        return result;
    }

    /// <summary>Replaces only the hits that start at one of <paramref name="offsets"/> (results the user kept).</summary>
    public static string ReplaceAt(string text, Regex regex, string replacement, bool useRegex, IReadOnlySet<int> offsets, out int count)
    {
        var n = 0;
        var result = regex.Replace(text, m =>
        {
            if (!offsets.Contains(m.Index)) return m.Value;
            n++;
            return useRegex ? m.Result(replacement) : replacement;
        });
        count = n;
        return result;
    }

    /// <summary>What one hit becomes (shown in the results while "Replace" is open).</summary>
    public static string PreviewReplacement(string hit, Regex regex, string replacement, bool useRegex)
    {
        if (!useRegex) return replacement;
        try
        {
            var m = regex.Match(hit);
            return m.Success ? m.Result(replacement) : replacement;
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException or NotSupportedException)
        {
            return replacement;
        }
    }
}
