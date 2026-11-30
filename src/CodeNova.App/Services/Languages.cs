using TextMateSharp.Grammars;

namespace CodeNova.App.Services;

/// <summary>Auto-closing pair of a language ("(" → ")", quotes not inside strings/comments).</summary>
public sealed record AutoPairInfo(string Open, string Close, IReadOnlyList<string> NotIn);

/// <summary>A language the editor can highlight (TextMate grammar) or plain text.</summary>
public sealed record LanguageInfo(string Id, string Name, string? Scope, string Comment)
{
    public string? BlockOpen { get; init; }
    public string? BlockClose { get; init; }
    public IReadOnlyList<AutoPairInfo> AutoPairs { get; init; } = [];
    public IReadOnlyList<string> Extensions { get; init; } = [];
}

/// <summary>
/// Language registry on top of TextMateSharp's bundled grammars (the VS Code grammar set) plus the grammars shipped
/// in the "Grammars" folder (Godot: GDScript, scenes, resources, shaders). One shared <see cref="RegistryOptions"/>
/// per theme variant; editors install their own TextMate model from it.
/// </summary>
public static class Languages
{
    public static readonly LanguageInfo PlainText = new("plaintext", "Plain Text", null, "");

    private static RegistryOptions? _dark;
    private static RegistryOptions? _light;
    private static List<LanguageInfo>? _all;
    private static Dictionary<string, IReadOnlyDictionary<string, LanguageSnippet>>? _grammarSnippets;

    public static string GrammarsDirectory => Path.Combine(AppPaths.AppDirectory, "Grammars");

    public static RegistryOptions Registry(bool dark)
    {
        if (dark) return _dark ??= Create(ThemeName.DarkPlus);
        return _light ??= Create(ThemeName.LightPlus);
    }

    private static RegistryOptions Create(ThemeName theme)
    {
        var registry = new RegistryOptions(theme);
        try
        {
            if (Directory.Exists(GrammarsDirectory)) registry.LoadFromLocalDir(GrammarsDirectory);
        }
        catch (Exception ex)
        {
            // A broken extra grammar must not take the bundled ones down.
            System.Diagnostics.Trace.WriteLine("Grammars: " + ex.Message);
        }

        return registry;
    }

    public static ThemeName ThemeFor(bool dark) => dark ? ThemeName.DarkPlus : ThemeName.LightPlus;

    // Files without a telling extension.
    private static readonly Dictionary<string, string> FileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Dockerfile"] = "dockerfile",
        ["Makefile"] = "makefile",
        ["CMakeLists.txt"] = "cmake",
        [".gitignore"] = "ignore",
        [".editorconfig"] = "ini",
        [".bashrc"] = "shellscript",
        [".zshrc"] = "shellscript",
        [".profile"] = "shellscript",
        ["project.godot"] = "gdresource"
    };

    /// <summary>Extensions the grammar set does not know: Unity shaders and UI Toolkit, Unity YAML assets, JSON-like files.</summary>
    private static readonly Dictionary<string, string> Extra = new(StringComparer.OrdinalIgnoreCase)
    {
        [".shader"] = "hlsl", [".compute"] = "hlsl", [".cginc"] = "hlsl", [".hlslinc"] = "hlsl", [".raytrace"] = "hlsl",
        [".uss"] = "css", [".tss"] = "css", [".uxml"] = "xml",
        [".unity"] = "yaml", [".prefab"] = "yaml", [".asset"] = "yaml", [".mat"] = "yaml", [".meta"] = "yaml", [".anim"] = "yaml",
        [".controller"] = "yaml", [".physicMaterial"] = "yaml",
        [".asmdef"] = "json", [".asmref"] = "json", [".inputactions"] = "json", [".code-workspace"] = "jsonc"
    };

    // Line comment fallback per language id when a grammar has no language configuration.
    private static readonly Dictionary<string, string> Comments = new(StringComparer.OrdinalIgnoreCase)
    {
        ["csharp"] = "//", ["c"] = "//", ["cpp"] = "//", ["java"] = "//", ["javascript"] = "//", ["typescript"] = "//",
        ["javascriptreact"] = "//", ["typescriptreact"] = "//", ["go"] = "//", ["rust"] = "//", ["swift"] = "//", ["php"] = "//",
        ["dart"] = "//", ["fsharp"] = "//", ["scss"] = "//", ["less"] = "//", ["jsonc"] = "//", ["groovy"] = "//", ["kotlin"] = "//",
        ["hlsl"] = "//", ["gdshader"] = "//",
        ["python"] = "#", ["powershell"] = "#", ["shellscript"] = "#", ["yaml"] = "#", ["ruby"] = "#", ["perl"] = "#", ["r"] = "#",
        ["dockerfile"] = "#", ["makefile"] = "#", ["ignore"] = "#", ["coffeescript"] = "#", ["julia"] = "#", ["toml"] = "#", ["cmake"] = "#",
        ["gdscript"] = "#", ["gdresource"] = ";", ["gdscene"] = ";",
        ["sql"] = "--", ["lua"] = "--", ["haskell"] = "--",
        ["bat"] = "::", ["ini"] = ";", ["clojure"] = ";", ["vb"] = "'", ["latex"] = "%", ["tex"] = "%", ["erlang"] = "%"
    };

    public static IReadOnlyList<LanguageInfo> All => _all ??= Load();

    private static List<LanguageInfo> Load()
    {
        var registry = Registry(true);
        var list = new List<LanguageInfo> { PlainText };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var lang in registry.GetAvailableLanguages())
        {
            if (!seen.Add(lang.Id)) continue;
            string? scope;
            try
            {
                scope = registry.GetScopeByLanguageId(lang.Id);
            }
            catch (Exception)
            {
                scope = null;
            }

            if (scope is null) continue;
            var name = lang.Aliases?.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)) ?? lang.Id;
            list.Add(FromConfiguration(lang, name, scope));
        }

        list.Sort((a, b) => a == PlainText ? -1 : b == PlainText ? 1 : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    private static LanguageInfo FromConfiguration(Language lang, string name, string scope)
    {
        var config = lang.Configuration;
        var line = config?.Comments?.LineComment;
        var block = config?.Comments?.BlockComment;
        var pairs = new List<AutoPairInfo>();
        try
        {
            if (config?.AutoClosingPairs is { } acp)
            {
                foreach (var p in acp.AutoPairs ?? [])
                {
                    if (!string.IsNullOrEmpty(p.Open) && !string.IsNullOrEmpty(p.Close))
                        pairs.Add(new AutoPairInfo(p.Open, p.Close, p.NotIn?.ToList() ?? []));
                }

                foreach (var p in acp.CharPairs ?? [])
                {
                    if (p is { Count: >= 2 }) pairs.Add(new AutoPairInfo(p[0].ToString(), p[1].ToString(), []));
                }
            }
        }
        catch (Exception)
        {
            // Unusual configuration: no auto-closing.
        }

        if (pairs.Count == 0)
        {
            // Sensible default for languages without configuration.
            pairs.AddRange([new("(", ")", []), new("[", "]", []), new("{", "}", []), new("\"", "\"", ["string"])]);
        }

        return new LanguageInfo(lang.Id, name, scope, string.IsNullOrEmpty(line) ? Comments.GetValueOrDefault(lang.Id, "") : line)
        {
            BlockOpen = block is { Count: >= 2 } ? block[0] : null,
            BlockClose = block is { Count: >= 2 } ? block[1] : null,
            AutoPairs = pairs,
            Extensions = lang.Extensions?.ToList() ?? []
        };
    }

    public static LanguageInfo ById(string? id) => All.FirstOrDefault(l => string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase)) ?? PlainText;

    public static LanguageInfo ForFile(string? path)
    {
        if (string.IsNullOrEmpty(path)) return PlainText;
        var name = Path.GetFileName(path);
        if (FileNames.TryGetValue(name, out var byName)) return ById(byName);
        var ext = Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext)) return PlainText;
        // A language picked by hand for this extension wins.
        if (AppHost.Settings.LanguageByExtension.TryGetValue(ext, out var remembered) && ById(remembered) is var r && r != PlainText) return r;
        if (Extra.TryGetValue(ext, out var extra) && ById(extra) is var e && e != PlainText) return e;
        try
        {
            var lang = Registry(true).GetLanguageByExtension(ext);
            return lang is null ? PlainText : ById(lang.Id);
        }
        catch (Exception)
        {
            return PlainText;
        }
    }

    /// <summary>Remembers a hand-picked language: for this extension and at the top of the picker.</summary>
    public static void Remember(string? path, LanguageInfo language)
    {
        var settings = AppHost.Settings;
        Core.Settings.AppSettings.AddRecent(settings.RecentLanguages, language.Id, 6);
        var ext = path is null ? "" : Path.GetExtension(path);
        if (ext.Length > 0)
        {
            settings.LanguageByExtension.Remove(ext);
            // Only store a real override – picking the default again forgets it.
            if (!string.Equals(ForFile(path).Id, language.Id, StringComparison.OrdinalIgnoreCase)) settings.LanguageByExtension[ext] = language.Id;
        }

        settings.Save();
    }

    /// <summary>Picker order: recently picked languages first, then all.</summary>
    public static IReadOnlyList<LanguageInfo> PickerOrder()
    {
        var recent = AppHost.Settings.RecentLanguages.Select(ById).Where(l => l != PlainText).Distinct().ToList();
        return [.. recent, .. All.Where(l => !recent.Contains(l))];
    }

    /// <summary>Snippets that come with the grammars (TextMateSharp ships the VS Code snippet files for many languages).</summary>
    public static IReadOnlyDictionary<string, LanguageSnippet>? GrammarSnippets(string languageId)
    {
        if (_grammarSnippets is null)
        {
            _grammarSnippets = new Dictionary<string, IReadOnlyDictionary<string, LanguageSnippet>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var def in Registry(true).GetAvailableGrammarDefinitions())
                {
                    if (def.LanguageSnippets?.Snippets is not { Count: > 0 } snippets || def.Contributes?.Languages is not { } langs) continue;
                    foreach (var l in langs)
                        _grammarSnippets.TryAdd(l.Id, snippets.ToDictionary(k => k.Key, k => k.Value));
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine("Snippets: " + ex.Message);
            }
        }

        return _grammarSnippets.GetValueOrDefault(languageId);
    }
}
