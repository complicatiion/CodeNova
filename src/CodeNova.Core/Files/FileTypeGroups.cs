namespace CodeNova.Core.Files;

/// <summary>A group of file types CodeNova can be registered for (one ProgID per group, e.g. CodeNova.Web).</summary>
public sealed record FileTypeGroup(string Id, string Icon, IReadOnlyList<string> Extensions)
{
    public string ProgId => "CodeNova." + char.ToUpperInvariant(Id[0]) + Id[1..];
}

/// <summary>
/// File type groups for "Open with" and default-app registration. Keep in sync with build/installer/codenova.iss
/// (tasks "filetypes\…").
/// </summary>
public static class FileTypeGroups
{
    public static IReadOnlyList<FileTypeGroup> All { get; } =
    [
        new("text", "file-text", [".txt", ".log", ".md", ".markdown", ".csv", ".tsv", ".ini", ".cfg", ".conf", ".env", ".properties", ".editorconfig", ".gitignore", ".gitattributes"]),
        new("web", "globe", [".html", ".htm", ".css", ".scss", ".sass", ".less", ".js", ".mjs", ".cjs", ".ts", ".tsx", ".jsx", ".vue", ".svelte", ".php", ".svg"]),
        new("data", "file-json", [".json", ".jsonc", ".xml", ".yml", ".yaml", ".toml", ".sql"]),
        new("scripts", "terminal", [".ps1", ".psm1", ".psd1", ".bat", ".cmd", ".sh", ".bash", ".py", ".rb", ".pl", ".lua"]),
        new("dotnet", "braces", [".cs", ".csx", ".vb", ".fs", ".csproj", ".vbproj", ".fsproj", ".sln", ".slnx", ".props", ".targets", ".axaml", ".xaml", ".resx", ".razor", ".cshtml"]),
        new("code", "code", [".c", ".h", ".cpp", ".hpp", ".cc", ".java", ".kt", ".go", ".rs", ".swift", ".dart"]),
        new("godot", "gamepad-2", [".gd", ".tscn", ".tres", ".gdshader", ".gdshaderinc", ".godot"]),
        new("unity", "box", [".shader", ".compute", ".cginc", ".hlsl", ".uss", ".uxml", ".asmdef", ".asmref"])
    ];

    public static FileTypeGroup? ById(string id) => All.FirstOrDefault(g => string.Equals(g.Id, id, StringComparison.OrdinalIgnoreCase));
}
