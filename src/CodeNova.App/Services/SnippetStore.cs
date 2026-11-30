using CodeNova.Core.Text;

namespace CodeNova.App.Services;

/// <summary>
/// Snippets per language: those that come with the grammars, the ones shipped with CodeNova (Data/snippets: Bootstrap,
/// GDScript, Unity) and the user's own files in the data folder (snippets/&lt;language id&gt;.json, snippets/global.json).
/// User files are re-read when they change.
/// </summary>
public static class SnippetStore
{
    private static readonly Dictionary<string, (DateTime Stamp, List<SnippetDefinition> Items)> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static string BundledDirectory => Path.Combine(AppPaths.AppDirectory, "Data", "snippets");

    public static string UserDirectory
    {
        get
        {
            var dir = Path.Combine(AppPaths.DataDirectory, "snippets");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>Languages that share snippets (Bootstrap HTML snippets also in PHP, Razor, Vue …).</summary>
    private static IEnumerable<string> Aliases(string languageId) => languageId.ToLowerInvariant() switch
    {
        "php" or "razor" or "aspnetcorerazor" or "vue" or "handlebars" or "django-html" or "twig" or "blade" => [languageId, "html"],
        "javascriptreact" => [languageId, "javascript"],
        "typescriptreact" => [languageId, "typescript"],
        _ => [languageId]
    };

    public static IReadOnlyList<SnippetDefinition> For(string languageId)
    {
        var result = new List<SnippetDefinition>();
        foreach (var id in Aliases(languageId))
        {
            if (Languages.GrammarSnippets(id) is { } grammar)
            {
                foreach (var (name, s) in grammar)
                {
                    if (!string.IsNullOrWhiteSpace(s.Prefix) && s.Body is { Length: > 0 })
                        result.Add(new SnippetDefinition(name, s.Prefix, string.Join("\n", s.Body), s.Description));
                }
            }

            result.AddRange(FromFile(Path.Combine(BundledDirectory, id + ".json")));
            result.AddRange(FromFile(Path.Combine(UserDirectory, id + ".json")));
        }

        result.AddRange(FromFile(Path.Combine(UserDirectory, "global.json")));
        // Later definitions (user files) replace earlier ones with the same prefix.
        return result.GroupBy(s => s.Prefix, StringComparer.Ordinal).Select(g => g.Last()).ToList();
    }

    private static List<SnippetDefinition> FromFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return [];
            var stamp = File.GetLastWriteTimeUtc(path);
            if (Cache.TryGetValue(path, out var cached) && cached.Stamp == stamp) return cached.Items;
            var items = Snippets.ParseFile(File.ReadAllText(path));
            Cache[path] = (stamp, items);
            return items;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Opens (and creates) the user's snippet file for a language.</summary>
    public static string UserFileFor(string languageId)
    {
        var path = Path.Combine(UserDirectory, (languageId == "plaintext" ? "global" : languageId) + ".json");
        if (!File.Exists(path))
        {
            File.WriteAllText(path, """
                {
                  // Your snippets. Tab stops: $1, ${2:default}, ${3|a,b|}, $0 = end. Variables: $TM_FILENAME, $TM_SELECTED_TEXT, $CURRENT_YEAR …
                  "Example": {
                    "prefix": "todo",
                    "body": ["// TODO(${1:me}): $0"],
                    "description": "TODO comment"
                  }
                }
                """);
        }

        return path;
    }
}
