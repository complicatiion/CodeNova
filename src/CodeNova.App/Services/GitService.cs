using CodeNova.Core.Git;

namespace CodeNova.App.Services;

/// <summary>
/// Shared Git state: the last status per repository (explorer colors, source control panel) and file contents at HEAD
/// (gutter change marks). Everything is read on demand; with "Git" off in the settings nothing runs.
/// </summary>
public static class GitService
{
    private static readonly Dictionary<string, GitStatus> Statuses = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Task<string?>> HeadCache = new(StringComparer.OrdinalIgnoreCase);

    public static bool Enabled => AppHost.Settings.Git && GitRepo.IsAvailable;

    /// <summary>A repository's status was refreshed (explorer, panel and gutters update).</summary>
    public static event Action<string>? StatusChanged;

    public static GitStatus? StatusOf(string root) => Statuses.GetValueOrDefault(root);

    public static void SetStatus(string root, GitStatus status)
    {
        var old = Statuses.GetValueOrDefault(root);
        Statuses[root] = status;
        // A commit, checkout or pull changes HEAD: forget cached HEAD contents of this repository.
        if (old is null || old.Branch != status.Branch || old.Ahead != status.Ahead || old.Files.Count != status.Files.Count) InvalidateHead(root);
        StatusChanged?.Invoke(root);
    }

    public static void InvalidateHead(string root)
    {
        foreach (var key in HeadCache.Keys.Where(k => k.StartsWith(root, StringComparison.OrdinalIgnoreCase)).ToList()) HeadCache.Remove(key);
    }

    /// <summary>Text of a file at HEAD (cached until the repository changes); null for new / untracked files.</summary>
    public static Task<string?> HeadTextAsync(string root, string file)
    {
        if (!HeadCache.TryGetValue(file, out var task))
        {
            task = GitRepo.ShowHeadAsync(root, file);
            HeadCache[file] = task;
        }

        return task;
    }

    /// <summary>State of a file or folder (a folder is "modified" when something below it changed).</summary>
    public static GitState StateOf(string path)
    {
        foreach (var status in Statuses.Values)
        {
            if (!path.StartsWith(status.Root, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var f in status.Files)
            {
                if (string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)) return f.State;
            }

            var prefix = path.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (status.Files.Any(f => f.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                return status.Files.Where(f => f.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Any(f => f.State == GitState.Conflict) ? GitState.Conflict : GitState.Modified;
        }

        return GitState.None;
    }
}
