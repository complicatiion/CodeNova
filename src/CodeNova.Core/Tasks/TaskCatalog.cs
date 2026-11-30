using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeNova.Core.Tasks;

/// <summary>A command CodeNova can run for a folder (build, run, test …).</summary>
public sealed record TaskSpec(string Label, string Command, IReadOnlyList<string> Args, string Cwd, string Group, string Source, bool IsDefault)
{
    public string CommandLine => string.Join(' ', new[] { Command }.Concat(Args).Select(a => a.Contains(' ') ? "\"" + a + "\"" : a));
}

/// <summary>
/// Tasks of a folder: <c>.codenova/tasks.json</c> plus detected ones – npm scripts (package.json), Godot
/// (project.godot) and .NET (*.sln / *.csproj).
/// <code>
/// { "tasks": [ { "label": "Build", "command": "npm", "args": ["run", "build"], "group": "build", "default": true } ] }
/// </code>
/// </summary>
public static class TaskCatalog
{
    public const string TasksFile = ".codenova/tasks.json";

    public static IReadOnlyList<TaskSpec> Load(string root, string? godotExecutable = null)
    {
        var list = new List<TaskSpec>();
        list.AddRange(FromTasksFile(root));
        list.AddRange(FromGodot(root, godotExecutable));
        list.AddRange(FromDotnet(root));
        list.AddRange(FromPackageJson(root));
        return list;
    }

    public static IEnumerable<TaskSpec> FromTasksFile(string root)
    {
        var path = Path.Combine(root, TasksFile);
        if (!File.Exists(path)) yield break;
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("tasks", out var tasks) || tasks.ValueKind != JsonValueKind.Array) yield break;
            foreach (var t in tasks.EnumerateArray())
            {
                var command = t.TryGetProperty("command", out var c) ? c.GetString() : null;
                if (string.IsNullOrWhiteSpace(command)) continue;
                var label = t.TryGetProperty("label", out var l) ? l.GetString() ?? command : command;
                var args = t.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(x => x.ToString()).ToList() : [];
                var cwd = t.TryGetProperty("cwd", out var w) && w.GetString() is { Length: > 0 } cw ? Path.GetFullPath(Path.Combine(root, cw)) : root;
                var group = t.TryGetProperty("group", out var g) ? g.GetString() ?? "none" : "none";
                var isDefault = t.TryGetProperty("default", out var d) && d.ValueKind == JsonValueKind.True;
                yield return new TaskSpec(label, command, args, cwd, group, "tasks.json", isDefault);
            }
        }
    }

    public static IEnumerable<TaskSpec> FromPackageJson(string root)
    {
        var path = Path.Combine(root, "package.json");
        if (!File.Exists(path)) yield break;
        Dictionary<string, string> scripts;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!doc.RootElement.TryGetProperty("scripts", out var s) || s.ValueKind != JsonValueKind.Object) yield break;
            scripts = s.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ToString());
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (var (name, _) in scripts)
        {
            var group = name is "build" ? "build" : name is "dev" or "start" or "serve" ? "run" : name is "test" ? "test" : "none";
            yield return new TaskSpec("npm: " + name, "npm", ["run", name], root, group, "npm", name is "build" or "dev");
        }
    }

    public static IEnumerable<TaskSpec> FromGodot(string root, string? godotExecutable)
    {
        if (!File.Exists(Path.Combine(root, "project.godot"))) yield break;
        var godot = godotExecutable ?? "godot";
        yield return new TaskSpec("Godot: run project", godot, ["--path", root], root, "run", "godot", true);
        yield return new TaskSpec("Godot: open editor", godot, ["--editor", "--path", root], root, "none", "godot", false);
        yield return new TaskSpec("Godot: check scripts", godot, ["--headless", "--path", root, "--check-only", "--quit"], root, "build", "godot", false);
    }

    public static IEnumerable<TaskSpec> FromDotnet(string root)
    {
        string? target;
        try
        {
            target = Directory.EnumerateFiles(root, "*.sln").Concat(Directory.EnumerateFiles(root, "*.slnx")).FirstOrDefault()
                     ?? Directory.EnumerateFiles(root, "*.csproj").FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        if (target is null) yield break;
        var name = Path.GetFileName(target);
        yield return new TaskSpec("dotnet build " + name, "dotnet", ["build", target], root, "build", "dotnet", true);
        yield return new TaskSpec("dotnet test " + name, "dotnet", ["test", target], root, "test", "dotnet", false);
        if (target.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            yield return new TaskSpec("dotnet run " + name, "dotnet", ["run", "--project", target], root, "run", "dotnet", true);
    }

    /// <summary>Default task of a group: the one marked default, else the first of that group.</summary>
    public static TaskSpec? DefaultFor(IReadOnlyList<TaskSpec> tasks, string group) =>
        tasks.FirstOrDefault(t => t.Group == group && t.IsDefault) ?? tasks.FirstOrDefault(t => t.Group == group);

    /// <summary>Starter tasks.json for "Configure tasks".</summary>
    public const string Template = """
        {
          // Tasks shown in Terminal → Run task. "group": build (Ctrl+Shift+B), run (F5), test or none.
          "tasks": [
            {
              "label": "Build",
              "command": "npm",
              "args": ["run", "build"],
              "group": "build",
              "default": true
            }
          ]
        }
        """;
}

public enum ProblemSeverity
{
    Error,
    Warning,
    Info
}

/// <summary>A file position found in tool output or text: "File.cs(42,13)", "src/app.ts:12:5", "res://player.gd:7".</summary>
public sealed record FileLocation(string Path, int Line, int Column, int MatchStart, int MatchLength, ProblemSeverity Severity, string Message);

public static partial class Locations
{
    // MSBuild / C# / Unity: path(line,col)
    [GeneratedRegex(@"(?<path>(?:[A-Za-z]:[\\/])?[^\s:()<>""'|*?,]+\.[A-Za-z0-9]+)\((?<line>\d+)(?:,(?<col>\d+))?\)")]
    private static partial Regex Parens();

    // tsc / eslint / gcc / Godot: path:line(:col)
    [GeneratedRegex(@"(?<path>(?:res://|[A-Za-z]:[\\/])?[^\s:()<>""'|*?,]+\.[A-Za-z0-9]+):(?<line>\d+)(?::(?<col>\d+))?")]
    private static partial Regex Colons();

    [GeneratedRegex(@"\b(error|fehler|err!|failed|exception)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorWord();

    [GeneratedRegex(@"\b(warning|warnung|warn)\b", RegexOptions.IgnoreCase)]
    private static partial Regex WarningWord();

    [GeneratedRegex(@"^(?<path>.+?)(?::(?<line>\d+))?(?::(?<col>\d+))?$")]
    private static partial Regex GotoPattern();

    /// <summary>"C:\p\file.gd:12:5" (command line --goto, Godot external editor) → path, line, column (1 when missing).</summary>
    public static (string Path, int Line, int Column) ParseGoto(string value)
    {
        var m = GotoPattern().Match(value.Trim().Trim('"'));
        var line = m.Groups["line"].Success ? int.Parse(m.Groups["line"].Value, System.Globalization.CultureInfo.InvariantCulture) : 1;
        var col = m.Groups["col"].Success ? int.Parse(m.Groups["col"].Value, System.Globalization.CultureInfo.InvariantCulture) : 1;
        return (m.Success ? m.Groups["path"].Value : value, Math.Max(1, line), Math.Max(1, col));
    }

    /// <summary>All file positions in a line whose file exists (relative paths resolved against <paramref name="baseDirs"/>).</summary>
    public static List<FileLocation> Find(string line, IReadOnlyList<string> baseDirs, string? godotRoot = null)
    {
        var result = new List<FileLocation>();
        var severity = ErrorWord().IsMatch(line) ? ProblemSeverity.Error : WarningWord().IsMatch(line) ? ProblemSeverity.Warning : ProblemSeverity.Info;
        foreach (var regex in new[] { Parens(), Colons() })
        {
            foreach (Match m in regex.Matches(line))
            {
                if (result.Any(r => m.Index < r.MatchStart + r.MatchLength && r.MatchStart < m.Index + m.Length)) continue;
                var raw = m.Groups["path"].Value;
                var resolved = Resolve(raw, baseDirs, godotRoot);
                if (resolved is null) continue;
                var ln = int.Parse(m.Groups["line"].Value, System.Globalization.CultureInfo.InvariantCulture);
                var col = m.Groups["col"].Success ? int.Parse(m.Groups["col"].Value, System.Globalization.CultureInfo.InvariantCulture) : 1;
                var message = line[(m.Index + m.Length)..].TrimStart(':', ' ', '-').Trim();
                result.Add(new FileLocation(resolved, Math.Max(1, ln), Math.Max(1, col), m.Index, m.Length, severity, message.Length > 0 ? message : line.Trim()));
            }
        }

        return result;
    }

    public static string? Resolve(string raw, IReadOnlyList<string> baseDirs, string? godotRoot)
    {
        try
        {
            if (raw.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
            {
                if (godotRoot is null) return null;
                var p = Path.GetFullPath(Path.Combine(godotRoot, raw[6..]));
                return File.Exists(p) ? p : null;
            }

            if (Path.IsPathRooted(raw)) return File.Exists(raw) ? Path.GetFullPath(raw) : null;
            foreach (var dir in baseDirs)
            {
                var p = Path.GetFullPath(Path.Combine(dir, raw));
                if (File.Exists(p)) return p;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
        }

        return null;
    }
}
