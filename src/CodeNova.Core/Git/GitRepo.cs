using System.Diagnostics;
using System.Text;

namespace CodeNova.Core.Git;

public enum GitState
{
    None,
    Modified,
    Added,
    Deleted,
    Renamed,
    Untracked,
    Conflict
}

/// <summary>One changed file of the working tree.</summary>
public sealed record GitFileStatus(string Path, string RelativePath, GitState State, bool Staged, bool Unstaged, string Code);

public sealed record GitStatus(string Root, string Branch, int Ahead, int Behind, IReadOnlyList<GitFileStatus> Files);

public sealed record GitResult(int ExitCode, string Output, string Error)
{
    public bool Ok => ExitCode == 0;
}

/// <summary>
/// Git through the git command line (nothing bundled): status, file at HEAD, stage / unstage, commit, push / pull, diff.
/// Every call is a short process; nothing runs in the background.
/// </summary>
public static class GitRepo
{
    private static string? _git;

    /// <summary>git executable (PATH, then Git for Windows' default folders); null when Git is not installed.</summary>
    public static string? Executable => _git ??= Find();

    public static bool IsAvailable => Executable is not null;

    private static string? Find()
    {
        var names = OperatingSystem.IsWindows() ? new[] { "git.exe", "git.cmd" } : ["git"];
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var n in names)
            {
                try
                {
                    var p = Path.Combine(dir.Trim('"'), n);
                    if (File.Exists(p)) return p;
                }
                catch (ArgumentException)
                {
                }
            }
        }

        if (OperatingSystem.IsWindows())
        {
            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            {
                var p = Path.Combine(root, "Git", "cmd", "git.exe");
                if (root.Length > 0 && File.Exists(p)) return p;
            }
        }

        return null;
    }

    /// <summary>Folder containing .git (a directory or, for worktrees and submodules, a file) at or above the path.</summary>
    public static string? FindRoot(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        for (; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            var git = Path.Combine(dir, ".git");
            if (Directory.Exists(git) || File.Exists(git)) return dir;
        }

        return null;
    }

    public static async Task<GitResult> RunAsync(string root, IEnumerable<string> args, CancellationToken ct = default, string? input = null)
    {
        if (Executable is not { } git) return new GitResult(-1, "", "git not found");
        var psi = new ProcessStartInfo(git)
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = input is not null,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        // Never wait for a password prompt or an editor; output in English for parsing.
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        psi.Environment["LC_ALL"] = "C";
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("core.quotepath=off");
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        if (p is null) return new GitResult(-1, "", "git could not be started");
        if (input is not null)
        {
            await p.StandardInput.WriteAsync(input);
            p.StandardInput.Close();
        }

        var output = p.StandardOutput.ReadToEndAsync(ct);
        var error = p.StandardError.ReadToEndAsync(ct);
        try
        {
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try
            {
                p.Kill(true);
            }
            catch (InvalidOperationException)
            {
            }

            throw;
        }

        return new GitResult(p.ExitCode, await output, await error);
    }

    public static async Task<GitStatus?> StatusAsync(string root, CancellationToken ct = default)
    {
        var r = await RunAsync(root, ["status", "--porcelain=v1", "-z", "-b", "--untracked-files=all"], ct);
        return r.Ok ? ParseStatus(root, r.Output) : null;
    }

    /// <summary>Parses <c>git status --porcelain=v1 -z -b</c>.</summary>
    public static GitStatus ParseStatus(string root, string output)
    {
        var entries = output.Split('\0');
        var branch = "";
        int ahead = 0, behind = 0;
        var files = new List<GitFileStatus>();
        for (var i = 0; i < entries.Length; i++)
        {
            var e = entries[i];
            if (e.Length < 3) continue;
            if (e.StartsWith("## ", StringComparison.Ordinal))
            {
                var head = e[3..];
                var bracket = head.IndexOf(" [", StringComparison.Ordinal);
                var info = bracket >= 0 ? head[(bracket + 2)..].TrimEnd(']') : "";
                if (bracket >= 0) head = head[..bracket];
                var dots = head.IndexOf("...", StringComparison.Ordinal);
                branch = (dots >= 0 ? head[..dots] : head).Replace("No commits yet on ", "");
                foreach (var part in info.Split(", ", StringSplitOptions.RemoveEmptyEntries))
                {
                    if (part.StartsWith("ahead ", StringComparison.Ordinal)) int.TryParse(part[6..], out ahead);
                    else if (part.StartsWith("behind ", StringComparison.Ordinal)) int.TryParse(part[7..], out behind);
                }

                continue;
            }

            var x = e[0];
            var y = e[1];
            var rel = e[3..];
            // Renames and copies are followed by the original path.
            if (x is 'R' or 'C') i++;
            var state = (x, y) switch
            {
                ('?', '?') => GitState.Untracked,
                ('U', _) or (_, 'U') or ('A', 'A') or ('D', 'D') => GitState.Conflict,
                ('A', _) => GitState.Added,
                ('R', _) or ('C', _) => GitState.Renamed,
                ('D', _) or (_, 'D') => GitState.Deleted,
                _ => GitState.Modified
            };
            var full = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
            files.Add(new GitFileStatus(full, rel, state, x is not (' ' or '?'), y is not ' ', $"{x}{y}"));
        }

        return new GitStatus(root, branch, ahead, behind, files);
    }

    /// <summary>Content of a file at HEAD (null for new or untracked files).</summary>
    public static async Task<string?> ShowHeadAsync(string root, string file, CancellationToken ct = default)
    {
        var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
        var r = await RunAsync(root, ["show", "HEAD:" + rel], ct);
        return r.Ok ? r.Output : null;
    }
}
