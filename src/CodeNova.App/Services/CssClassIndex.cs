using CodeNova.Core.Web;

namespace CodeNova.App.Services;

/// <summary>
/// Class names for completion inside <c>class="…"</c>: every stylesheet of the workspace (compiled Tailwind output
/// included) plus the bundled Bootstrap 5 class list. Scanned in the background, refreshed when a stylesheet changes.
/// </summary>
public static class CssClassIndex
{
    private static readonly Dictionary<string, Task<IReadOnlyList<string>>> Workspaces = new(StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyList<string>? _bootstrap;

    private const int MaxFiles = 400;
    private const long MaxFileBytes = 4 * 1024 * 1024;

    public static bool IsStylesheet(string? path) => Path.GetExtension(path ?? "").ToLowerInvariant() is ".css" or ".scss" or ".less";

    public static IReadOnlyList<string> Bootstrap
    {
        get
        {
            if (_bootstrap is not null) return _bootstrap;
            try
            {
                var path = Path.Combine(AppPaths.AppDirectory, "Data", "bootstrap-classes.txt");
                _bootstrap = File.Exists(path)
                    ? File.ReadLines(path).Where(l => l.Length > 0 && l[0] != '#').ToList()
                    : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _bootstrap = [];
            }

            return _bootstrap;
        }
    }

    /// <summary>Workspace classes (empty while the first scan runs).</summary>
    public static IReadOnlyList<string> ForWorkspace(string? root)
    {
        if (root is null) return [];
        if (!Workspaces.TryGetValue(root, out var task))
        {
            task = Task.Run(() => Scan(root));
            Workspaces[root] = task;
        }

        return task.IsCompletedSuccessfully ? task.Result : [];
    }

    /// <summary>A stylesheet was saved or changed on disk: rescan its workspace on next use.</summary>
    public static void Invalidate(string path)
    {
        if (!IsStylesheet(path)) return;
        foreach (var root in Workspaces.Keys.Where(r => path.StartsWith(r, StringComparison.OrdinalIgnoreCase)).ToList()) Workspaces.Remove(root);
    }

    private static IReadOnlyList<string> Scan(string root)
    {
        var skip = new HashSet<string>(AppHost.Settings.SearchSkipFolders, StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var files = 0;
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0 && files < MaxFiles)
        {
            var dir = stack.Pop();
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    if (!skip.Contains(Path.GetFileName(sub))) stack.Push(sub);
                }

                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    if (!IsStylesheet(file) || file.EndsWith(".min.css", StringComparison.OrdinalIgnoreCase) && names.Count > 0) continue;
                    if (new FileInfo(file).Length > MaxFileBytes) continue;
                    foreach (var n in CssClasses.Extract(File.ReadAllText(file))) names.Add(n);
                    if (++files >= MaxFiles) break;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return names.OrderBy(n => n, StringComparer.Ordinal).ToList();
    }
}
