using System.Text;
using System.Text.RegularExpressions;

namespace CodeNova.Core.Files;

/// <summary>
/// Include/exclude filter for "Find in files" and the explorer. Patterns are comma separated globs:
/// <c>*.cs</c> matches file names, <c>src/**/*.ts</c> matches paths relative to the root (<c>/</c> separators).
/// Excluded folder names (e.g. <c>node_modules</c>) are skipped as a whole.
/// </summary>
public sealed class PathFilter
{
    private readonly Regex[] _include;
    private readonly Regex[] _exclude;
    private readonly HashSet<string> _skipFolders;

    public PathFilter(string? include, string? exclude, IEnumerable<string>? skipFolders = null)
    {
        _include = Parse(include);
        _exclude = Parse(exclude);
        _skipFolders = new HashSet<string>(skipFolders ?? [], StringComparer.OrdinalIgnoreCase);
    }

    public static PathFilter All { get; } = new(null, null);

    public bool SkipFolder(string name) => _skipFolders.Contains(name);

    /// <param name="relativePath">Path relative to the search root with <c>/</c> separators.</param>
    public bool Matches(string relativePath)
    {
        var name = relativePath[(relativePath.LastIndexOf('/') + 1)..];
        if (_exclude.Any(r => r.IsMatch(Pick(r, name, relativePath)))) return false;
        return _include.Length == 0 || _include.Any(r => r.IsMatch(Pick(r, name, relativePath)));
    }

    // Patterns without a slash match the file name, others the relative path (flag stored in the regex options).
    private static string Pick(Regex r, string name, string path) => (r.Options & RegexOptions.ExplicitCapture) != 0 ? path : name;

    private static Regex[] Parse(string? patterns)
    {
        if (string.IsNullOrWhiteSpace(patterns)) return [];
        return patterns.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Replace('\\', '/').TrimStart('/'))
            .Where(p => p.Length > 0)
            .Select(p => new Regex("^" + GlobToRegex(p) + "$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | (p.Contains('/') ? RegexOptions.ExplicitCapture : RegexOptions.None)))
            .ToArray();
    }

    internal static string GlobToRegex(string glob)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            if (c == '*')
            {
                if (i + 1 < glob.Length && glob[i + 1] == '*')
                {
                    i++;
                    // "**/" also matches no folder at all
                    if (i + 1 < glob.Length && glob[i + 1] == '/')
                    {
                        i++;
                        sb.Append("(?:.*/)?");
                    }
                    else
                    {
                        sb.Append(".*");
                    }
                }
                else
                {
                    sb.Append("[^/]*");
                }
            }
            else if (c == '?')
            {
                sb.Append("[^/]");
            }
            else
            {
                sb.Append(Regex.Escape(c.ToString()));
            }
        }

        return sb.ToString();
    }
}
