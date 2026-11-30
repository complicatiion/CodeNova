using System.Collections.ObjectModel;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using CodeNova.App.Localization;
using CodeNova.App.Services;
using CodeNova.App.Views;
using CodeNova.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CodeNova.App.ViewModels;

/// <summary>Entry of the explorer tree. Folders load their children when they are expanded for the first time.</summary>
public sealed partial class FileNode : ObservableObject
{
    private static readonly FileNode Placeholder = new(null, "", "", false);
    private bool _loaded;

    public FileNode(ExplorerViewModel? owner, string path, string name, bool isDirectory)
    {
        Owner = owner;
        FullPath = path;
        _name = name;
        IsDirectory = isDirectory;
        if (isDirectory && owner is not null) Children.Add(Placeholder);
    }

    public ExplorerViewModel? Owner { get; }

    [ObservableProperty]
    private string _name;

    public string FullPath { get; private set; }

    public bool IsDirectory { get; }

    public ObservableCollection<FileNode> Children { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Icon))]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Git state (explorer color and letter).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GitLetter))]
    [NotifyPropertyChangedFor(nameof(IsGitModified))]
    [NotifyPropertyChangedFor(nameof(IsGitAdded))]
    [NotifyPropertyChangedFor(nameof(IsGitDeleted))]
    [NotifyPropertyChangedFor(nameof(IsGitConflict))]
    private Core.Git.GitState _git;

    public bool IsGitModified => Git is Core.Git.GitState.Modified or Core.Git.GitState.Renamed;
    public bool IsGitAdded => Git is Core.Git.GitState.Added or Core.Git.GitState.Untracked;
    public bool IsGitDeleted => Git == Core.Git.GitState.Deleted;
    public bool IsGitConflict => Git == Core.Git.GitState.Conflict;

    /// <summary>Letter shown right of a changed file (folders only get the color).</summary>
    public string? GitLetter => IsDirectory ? null : Git switch
    {
        Core.Git.GitState.Modified => "M",
        Core.Git.GitState.Renamed => "R",
        Core.Git.GitState.Added => "A",
        Core.Git.GitState.Untracked => "U",
        Core.Git.GitState.Deleted => "D",
        Core.Git.GitState.Conflict => "!",
        _ => null
    };

    public string Icon => IsDirectory ? IsExpanded ? "folder-open" : "folder" : FileIcons.For(Name);

    public bool IsLoaded => _loaded;

    partial void OnIsExpandedChanged(bool value)
    {
        if (value && !_loaded) Load();
    }

    public void Load()
    {
        if (!IsDirectory || Owner is null) return;
        _loaded = true;
        var entries = Owner.ReadDirectory(FullPath);
        Children.Clear();
        foreach (var e in entries) Children.Add(e);
    }

    /// <summary>Re-reads the folder and keeps the expanded state of subfolders.</summary>
    public void Refresh()
    {
        if (!_loaded || Owner is null) return;
        var expanded = Children.Where(c => c.IsDirectory && c.IsExpanded).Select(c => c.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = Owner.ReadDirectory(FullPath);
        Children.Clear();
        foreach (var e in fresh)
        {
            Children.Add(e);
            if (expanded.Contains(e.FullPath)) e.IsExpanded = true;
        }
    }
}

/// <summary>Generic file icons by extension (Lucide glyphs, no brand logos).</summary>
public static class FileIcons
{
    public static string For(string name)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        return ext switch
        {
            ".json" or ".jsonc" => "file-json",
            ".cs" or ".js" or ".ts" or ".tsx" or ".jsx" or ".py" or ".java" or ".cpp" or ".c" or ".h" or ".go" or ".rs" or ".php" or ".rb"
                or ".ps1" or ".psm1" or ".sh" or ".bat" or ".cmd" or ".lua" or ".kt" or ".swift" or ".vb" or ".fs" => "files-code",
            ".html" or ".htm" or ".xml" or ".xaml" or ".axaml" or ".svg" or ".csproj" or ".props" or ".vue" => "code-xml",
            ".css" or ".scss" or ".less" or ".sass" => "palette",
            ".md" or ".txt" or ".log" or ".ini" or ".cfg" or ".conf" or ".yml" or ".yaml" or ".toml" => "file-text",
            ".key" or ".pem" or ".crt" or ".cer" or ".pfx" => "file-key",
            ".zip" or ".7z" or ".rar" or ".gz" or ".tar" => "archive",
            ".sql" or ".db" or ".sqlite" => "database",
            _ => "file"
        };
    }
}

/// <summary>The explorer of a window: one workspace folder, lazily loaded tree, file system watcher.</summary>
public sealed partial class ExplorerViewModel : ObservableObject, IDisposable
{
    private readonly MainWindowViewModel _owner;
    private FileSystemWatcher? _watcher;
    private readonly HashSet<string> _dirtyFolders = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _refreshTimer;

    public ExplorerViewModel(MainWindowViewModel owner)
    {
        _owner = owner;
        GitService.StatusChanged += OnGitStatus;
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _refreshTimer.Tick += (_, _) => FlushRefresh();
    }

    public ObservableCollection<FileNode> Roots { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RootName))]
    [NotifyPropertyChangedFor(nameof(HasRoot))]
    private string? _rootPath;

    public string? RootName => RootPath is null ? null : Path.GetFileName(RootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) is { Length: > 0 } n ? n : RootPath;

    public bool HasRoot => RootPath is not null;

    [ObservableProperty]
    private FileNode? _selected;

    public void SetRoot(string? path)
    {
        _watcher?.Dispose();
        _watcher = null;
        Roots.Clear();
        RootPath = path is null ? null : Path.GetFullPath(path);
        _owner.Scm.Schedule();
        if (RootPath is null) return;

        var root = new FileNode(this, RootPath, RootName ?? RootPath, true);
        Roots.Add(root);
        root.IsExpanded = true;

        try
        {
            _watcher = new FileSystemWatcher(RootPath)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                InternalBufferSize = 64 * 1024
            };
            _watcher.Created += OnFsChanged;
            // Content changes (build tools, other editors) refresh an open live preview.
            _watcher.Changed += (_, e) => Dispatcher.UIThread.Post(() =>
            {
                LivePreview.OnFileChangedOnDisk(e.FullPath);
                // Edits by other programs and git itself (.git/index, HEAD) change the status.
                _owner.Scm.Schedule();
            });
            _watcher.Deleted += OnFsChanged;
            _watcher.Renamed += (s, e) =>
            {
                OnFsChanged(s, e);
                Queue(Path.GetDirectoryName(e.OldFullPath));
            };
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            _watcher = null;
        }
    }

    private void OnFsChanged(object sender, FileSystemEventArgs e)
    {
        Queue(Path.GetDirectoryName(e.FullPath));
        Dispatcher.UIThread.Post(_owner.Scm.Schedule);
    }

    private void Queue(string? folder)
    {
        if (folder is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            _dirtyFolders.Add(folder);
            _refreshTimer.Stop();
            _refreshTimer.Start();
        });
    }

    private void FlushRefresh()
    {
        _refreshTimer.Stop();
        foreach (var folder in _dirtyFolders.ToList())
        {
            if (FindNode(folder) is { IsLoaded: true } node) node.Refresh();
        }

        _dirtyFolders.Clear();
    }

    public void RefreshFor(string filePath) => Queue(Path.GetDirectoryName(filePath));

    public List<FileNode> ReadDirectory(string path)
    {
        var hidden = HiddenFilter();
        var result = new List<FileNode>();
        try
        {
            var dir = new DirectoryInfo(path);
            foreach (var d in dir.EnumerateDirectories().Where(d => !hidden.Matches(d.Name)).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
                result.Add(new FileNode(this, d.FullName, d.Name, true) { Git = GitStateOf(d.FullName) });
            foreach (var f in dir.EnumerateFiles().Where(f => !hidden.Matches(f.Name)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                result.Add(new FileNode(this, f.FullName, f.Name, false) { Git = GitStateOf(f.FullName) });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return result;
    }

    /// <summary>Hidden names: exact names or wildcards (<c>*.meta</c>); Unity .meta files when that option is on.</summary>
    private static CodeNova.Core.Files.PathFilter HiddenFilter()
    {
        var patterns = AppHost.Settings.ExplorerHidden.ToList();
        if (AppHost.Settings.HideUnityMeta) patterns.Add("*.meta");
        return new CodeNova.Core.Files.PathFilter(string.Join(',', patterns), null);
    }

    /// <summary>Unity keeps a "name.meta" next to every asset; it has to move and go together with the asset.</summary>
    private static string? MetaOf(string path)
    {
        var meta = path.TrimEnd(Path.DirectorySeparatorChar) + ".meta";
        return File.Exists(meta) ? meta : null;
    }

    private FileNode? FindNode(string path)
    {
        foreach (var root in Roots)
        {
            if (Find(root, path) is { } hit) return hit;
        }

        return null;

        static FileNode? Find(FileNode node, string path)
        {
            if (string.Equals(node.FullPath.TrimEnd('\\', '/'), path.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return node;
            if (!node.IsDirectory || !node.IsLoaded) return null;
            if (!path.StartsWith(node.FullPath, StringComparison.OrdinalIgnoreCase)) return null;
            foreach (var c in node.Children)
            {
                if (Find(c, path) is { } hit) return hit;
            }

            return null;
        }
    }

    /// <summary>Selects the file of the active tab in the tree (only where its folders are already loaded unless <paramref name="expand"/>).</summary>
    public void Reveal(string path, bool expand)
    {
        if (RootPath is null || !path.StartsWith(RootPath, StringComparison.OrdinalIgnoreCase)) return;
        if (expand)
        {
            var rel = Path.GetRelativePath(RootPath, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var current = Roots.FirstOrDefault();
            foreach (var part in rel.SkipLast(1))
            {
                if (current is null) return;
                current.IsExpanded = true;
                current = current.Children.FirstOrDefault(c => string.Equals(c.Name, part, StringComparison.OrdinalIgnoreCase));
            }

            if (current is not null) current.IsExpanded = true;
        }

        if (FindNode(path) is { } node) Selected = node;
    }

    // ---- Commands (context menu and toolbar)

    private string TargetFolder(FileNode? node)
    {
        node ??= Selected;
        if (node is null) return RootPath!;
        return node.IsDirectory ? node.FullPath : Path.GetDirectoryName(node.FullPath)!;
    }

    [RelayCommand]
    private async Task Open(FileNode? node)
    {
        node ??= Selected;
        if (node is null) return;
        if (node.IsDirectory) node.IsExpanded = !node.IsExpanded;
        else await _owner.OpenPathAsync(node.FullPath);
    }

    [RelayCommand]
    private async Task OpenToSide(FileNode? node)
    {
        if (node is null || node.IsDirectory) return;
        var tab = await _owner.OpenPathAsync(node.FullPath);
        if (tab is not null) _owner.SplitRightCommand.Execute(null);
    }

    [RelayCommand]
    private async Task NewFile(FileNode? node)
    {
        if (RootPath is null || _owner.Window is null) return;
        var folder = TargetFolder(node);
        var name = await Dialogs.Input(_owner.Window, Loc.T("Explorer.NewFile"), Loc.T("Explorer.Name"), "", Loc.T("Explorer.Create"), "file-plus");
        if (string.IsNullOrWhiteSpace(name)) return;
        var path = Path.Combine(folder, name.Trim());
        try
        {
            if (File.Exists(path) || Directory.Exists(path)) throw new IOException(Loc.F("Explorer.Exists", name));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await Dialogs.Info(_owner.Window, Loc.T("Explorer.ErrorTitle"), ex.Message);
            return;
        }

        Queue(folder);
        await _owner.OpenPathAsync(path);
    }

    [RelayCommand]
    private async Task NewFolder(FileNode? node)
    {
        if (RootPath is null || _owner.Window is null) return;
        var folder = TargetFolder(node);
        var name = await Dialogs.Input(_owner.Window, Loc.T("Explorer.NewFolder"), Loc.T("Explorer.Name"), "", Loc.T("Explorer.Create"), "folder-plus");
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            var path = Path.Combine(folder, name.Trim());
            if (File.Exists(path) || Directory.Exists(path)) throw new IOException(Loc.F("Explorer.Exists", name));
            Directory.CreateDirectory(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await Dialogs.Info(_owner.Window, Loc.T("Explorer.ErrorTitle"), ex.Message);
            return;
        }

        Queue(folder);
    }

    [RelayCommand]
    private async Task Rename(FileNode? node)
    {
        node ??= Selected;
        if (node is null || _owner.Window is null || node.FullPath == RootPath) return;
        var name = await Dialogs.Input(_owner.Window, Loc.T("Explorer.Rename"), Loc.T("Explorer.Name"), node.Name, Loc.T("Explorer.Rename"), "pencil");
        if (string.IsNullOrWhiteSpace(name) || name == node.Name) return;
        var target = Path.Combine(Path.GetDirectoryName(node.FullPath)!, name.Trim());
        try
        {
            var meta = MetaOf(node.FullPath);
            if (node.IsDirectory) Directory.Move(node.FullPath, target);
            else File.Move(node.FullPath, target);
            if (meta is not null && !File.Exists(target + ".meta")) File.Move(meta, target + ".meta");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await Dialogs.Info(_owner.Window, Loc.T("Explorer.ErrorTitle"), ex.Message);
            return;
        }

        // An open document follows its file.
        if (!node.IsDirectory && DocumentManager.Find(node.FullPath) is { } doc)
        {
            var old = doc.Path;
            doc.Path = target;
            doc.Document.FileName = target;
            doc.Language = Languages.ForFile(target);
            DocumentManager.Rename(doc, old);
            // The language server knows the file under its old name: close it there and open it again.
            LspManager.Untrack(doc);
            LspManager.Track(doc);
        }

        Queue(Path.GetDirectoryName(node.FullPath));
    }

    [RelayCommand]
    private async Task Delete(FileNode? node)
    {
        node ??= Selected;
        if (node is null || _owner.Window is null || node.FullPath == RootPath) return;
        var message = Shell.UsesRecycleBin ? Loc.F("Explorer.DeleteRecycle", node.Name) : Loc.F("Explorer.DeleteForever", node.Name);
        if (!await Dialogs.Confirm(_owner.Window, Loc.T("Explorer.Delete"), message, Loc.T("Explorer.Delete"), "trash-2", danger: true)) return;
        try
        {
            var meta = MetaOf(node.FullPath);
            Shell.Delete(node.FullPath);
            if (meta is not null) Shell.Delete(meta);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            await Dialogs.Info(_owner.Window, Loc.T("Explorer.ErrorTitle"), ex.Message);
            return;
        }

        Queue(Path.GetDirectoryName(node.FullPath));
    }

    [RelayCommand]
    private async Task CopyPath(FileNode? node)
    {
        node ??= Selected;
        if (node is not null && _owner.Window?.Clipboard is { } cb) await cb.SetTextAsync(node.FullPath);
    }

    [RelayCommand]
    private async Task CopyRelativePath(FileNode? node)
    {
        node ??= Selected;
        if (node is not null && RootPath is not null && _owner.Window?.Clipboard is { } cb)
            await cb.SetTextAsync(Path.GetRelativePath(RootPath, node.FullPath).Replace('\\', '/'));
    }

    [RelayCommand]
    private void RevealInShell(FileNode? node)
    {
        node ??= Selected;
        if (node is not null) Shell.Reveal(node.FullPath);
    }

    [RelayCommand]
    private void Refresh()
    {
        foreach (var r in Roots) r.Refresh();
    }

    [RelayCommand]
    private void CollapseAll()
    {
        foreach (var r in Roots)
        {
            foreach (var c in r.Children) Collapse(c);
        }

        static void Collapse(FileNode n)
        {
            n.IsExpanded = false;
            foreach (var c in n.Children) Collapse(c);
        }
    }

    [RelayCommand]
    private void RevealActive()
    {
        if (_owner.ActiveEditor?.Document.Path is { } p) Reveal(p, expand: true);
    }

    private static Core.Git.GitState GitStateOf(string path) => GitService.Enabled ? GitService.StateOf(path) : Core.Git.GitState.None;

    /// <summary>New Git status: recolor the loaded part of the tree.</summary>
    private void OnGitStatus(string root)
    {
        if (RootPath is null || !(RootPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || root.StartsWith(RootPath, StringComparison.OrdinalIgnoreCase))) return;
        void Walk(FileNode n)
        {
            n.Git = GitStateOf(n.FullPath);
            if (n.IsDirectory && n.IsLoaded)
            {
                foreach (var c in n.Children) Walk(c);
            }
        }

        foreach (var r in Roots) Walk(r);
    }

    public void Dispose()
    {
        GitService.StatusChanged -= OnGitStatus;
        _watcher?.Dispose();
        _watcher = null;
        _refreshTimer.Stop();
    }
}
