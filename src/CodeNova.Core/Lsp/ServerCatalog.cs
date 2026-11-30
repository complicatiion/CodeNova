namespace CodeNova.Core.Lsp;

/// <summary>A language server CodeNova knows how to start (or connect to).</summary>
public sealed record ServerSpec(
    string Id,
    string Name,
    IReadOnlyList<string> LanguageIds,
    IReadOnlyList<string> Commands,
    IReadOnlyList<string> Args,
    string InstallHint,
    int? TcpPort = null,
    object? InitializationOptions = null);

/// <summary>
/// Known language servers. None is shipped: CodeNova looks for them on the PATH, in the global npm folder and in the
/// .NET tools folder, and shows the install command when one is missing.
/// </summary>
public static class ServerCatalog
{
    public static IReadOnlyList<ServerSpec> All { get; } =
    [
        new("html", "HTML (vscode-html-language-server)", ["html"], ["vscode-html-language-server"], ["--stdio"],
            "npm install -g vscode-langservers-extracted", InitializationOptions: new { provideFormatter = true, embeddedLanguages = new { css = true, javascript = true } }),
        new("css", "CSS / SCSS / Less (vscode-css-language-server)", ["css", "scss", "less"], ["vscode-css-language-server"], ["--stdio"],
            "npm install -g vscode-langservers-extracted", InitializationOptions: new { provideFormatter = true }),
        new("json", "JSON (vscode-json-language-server)", ["json", "jsonc"], ["vscode-json-language-server"], ["--stdio"],
            "npm install -g vscode-langservers-extracted", InitializationOptions: new { provideFormatter = true }),
        new("typescript", "JavaScript / TypeScript (typescript-language-server)", ["javascript", "typescript", "javascriptreact", "typescriptreact"],
            ["typescript-language-server"], ["--stdio"], "npm install -g typescript typescript-language-server"),
        new("csharp", "C# (csharp-ls)", ["csharp"], ["csharp-ls"], [], "dotnet tool install --global csharp-ls"),
        new("python", "Python (pyright)", ["python"], ["pyright-langserver"], ["--stdio"], "npm install -g pyright"),
        new("gdscript", "GDScript (Godot editor)", ["gdscript"], [], [], "Start the Godot editor with the project open (Editor Settings → Network → Language Server)", TcpPort: 6005)
    ];

    public static ServerSpec? ForLanguage(string languageId) =>
        All.FirstOrDefault(s => s.LanguageIds.Contains(languageId, StringComparer.OrdinalIgnoreCase));

    /// <summary>Full path of the first command found, or null.</summary>
    public static string? Find(ServerSpec spec)
    {
        foreach (var command in spec.Commands)
        {
            if (FindExecutable(command) is { } path) return path;
        }

        return null;
    }

    public static string? FindExecutable(string command)
    {
        var dirs = new List<string>();
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (appData.Length > 0) dirs.Add(Path.Combine(appData, "npm"));
        if (home.Length > 0)
        {
            dirs.Add(Path.Combine(home, ".dotnet", "tools"));
            dirs.Add(Path.Combine(home, ".npm-global", "bin"));
            dirs.Add(Path.Combine(home, ".local", "bin"));
        }

        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".cmd", ".bat", ""] : [""];
        foreach (var dir in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var ext in extensions)
            {
                try
                {
                    var candidate = Path.Combine(dir, command + ext);
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException)
                {
                    // Broken PATH entry.
                }
            }
        }

        return null;
    }
}
