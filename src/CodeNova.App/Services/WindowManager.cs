using Avalonia;
using Avalonia.Controls;
using CodeNova.App.ViewModels;
using CodeNova.App.Views;
using CodeNova.Core.Settings;

namespace CodeNova.App.Services;

/// <summary>All CodeNova windows of this process: startup, session restore, tabs moved to new windows, exit.</summary>
public sealed class WindowManager
{
    private readonly List<MainWindow> _windows = [];
    private List<WindowSession>? _exitSessions;

    public IReadOnlyList<MainWindow> All => _windows;

    public bool IsExiting { get; private set; }

    public MainWindow? Active => _windows.FirstOrDefault(w => w.IsActive) ?? _windows.LastOrDefault();

    private MainWindow Create(bool usePlacement, PixelPoint? at = null)
    {
        var window = new MainWindow();
        var p = AppHost.Settings.Window;
        if (at is { } point)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = new PixelPoint(point.X - 120, Math.Max(0, point.Y - 20));
            window.Width = Math.Max(900, p.Width * 0.8);
            window.Height = Math.Max(560, p.Height * 0.8);
        }
        else if (usePlacement)
        {
            window.Width = p.Width;
            window.Height = p.Height;
            if (p.Maximized) window.WindowState = WindowState.Maximized;
        }
        else if (Active is { } current)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = new PixelPoint(current.Position.X + 40, current.Position.Y + 40);
            window.Width = current.Bounds.Width;
            window.Height = current.Bounds.Height;
        }

        _windows.Add(window);
        window.Closed += (_, _) => OnClosed(window);
        window.Show();
        return window;
    }

    /// <summary>First window(s): files/folders from the command line, otherwise the last session.</summary>
    /// <summary>Splits arguments into plain paths and "--goto file:line:col" targets.</summary>
    private static (List<string> Paths, List<(string Path, int Line, int Column)> Gotos) Split(string[] args)
    {
        var paths = new List<string>();
        var gotos = new List<(string, int, int)>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--goto" && i + 1 < args.Length) gotos.Add(Core.Tasks.Locations.ParseGoto(args[++i]));
            else if (!args[i].StartsWith("--", StringComparison.Ordinal)) paths.Add(args[i]);
        }

        return (paths, gotos);
    }

    private static async Task OpenGotosAsync(MainWindow window, IEnumerable<(string Path, int Line, int Column)> gotos)
    {
        foreach (var (path, line, col) in gotos) await window.ViewModel.OpenAtLineAsync(path, line, col);
    }

    public MainWindow OpenStartup(string[] args)
    {
        var (paths, gotos) = Split(args);
        if (gotos.Count > 0)
        {
            // Opened from Godot / a script: restore the session as usual, then jump to the position.
            var w0 = OpenStartup(paths.ToArray());
            _ = OpenGotosAsync(w0, gotos);
            return w0;
        }

        var settings = AppHost.Settings;
        if (paths.Count > 0)
        {
            var w = Create(true);
            _ = OpenPathsAsync(w, paths);
            return w;
        }

        List<WindowSession> sessions = settings.RestoreSession ? [.. settings.Session] : [];
        CleanBackups(sessions);
        if (sessions.Count == 0)
        {
            var w = Create(true);
            if (settings.RecentFiles.Count == 0) w.ViewModel.NewFileCommand.Execute(null);
            return w;
        }

        MainWindow? first = null;
        foreach (var session in sessions)
        {
            var w = Create(first is null);
            _ = w.ViewModel.RestoreAsync(session);
            first ??= w;
        }

        return first!;
    }

    /// <summary>Hot exit backups that no session refers to any more are deleted.</summary>
    private static void CleanBackups(IEnumerable<WindowSession> sessions)
    {
        try
        {
            var dir = Path.Combine(AppPaths.DataDirectory, "backups");
            if (!Directory.Exists(dir)) return;
            var keep = new HashSet<string>(sessions.SelectMany(s => s.Backups).Select(b => b.File), StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                if (!keep.Contains(Path.GetFileName(f))) File.Delete(f);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static async Task OpenPathsAsync(MainWindow window, IEnumerable<string> paths)
    {
        foreach (var path in paths) await window.ViewModel.OpenPathAsync(path);
    }

    /// <summary>A second start handed over its arguments: folders open in a new window, files in the active one.</summary>
    public void HandleForwarded(string[] args)
    {
        var (paths, gotos) = Split(args);
        var target = Active ?? Create(true);
        if (gotos.Count > 0) _ = OpenGotosAsync(target, gotos);
        var folders = paths.Where(Directory.Exists).ToList();
        foreach (var folder in folders)
        {
            var vm = target.ViewModel;
            if (vm.Explorer.RootPath is null && !vm.AllTabs.Any(t => t.IsDirty)) vm.OpenFolder(folder);
            else Create(false).ViewModel.OpenFolder(folder);
        }

        _ = OpenPathsAsync(target, paths.Where(File.Exists));
        Bring(target);
    }

    public static void Bring(Window window)
    {
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        // Windows blocks focus stealing; a short topmost toggle brings the window to the front.
        window.Topmost = true;
        window.Topmost = false;
    }

    public MainWindow OpenEmpty() => Create(false);

    /// <summary>New window with a tab that was dragged out or moved via the tab menu.</summary>
    public MainWindow OpenWithTab(TabViewModel tab, PixelPoint? at)
    {
        var w = Create(false, at);
        w.ViewModel.Primary.Add(tab);
        if (tab is EditorTabViewModel e) e.Focus();
        return w;
    }

    /// <summary>Moves a tab into another window (dropped onto it).</summary>
    public static void MoveTo(TabViewModel tab, MainWindowViewModel source, MainWindow target)
    {
        source.TakeOut(tab);
        var vm = target.ViewModel;
        if (tab is EditorTabViewModel e && vm.ActiveGroup.FindEditor(e.Document) is { } existing)
        {
            tab.Close();
            vm.ActiveGroup.Selected = existing;
        }
        else
        {
            vm.ActiveGroup.Add(tab);
        }

        Bring(target);
    }

    public MainWindow? WindowAt(PixelPoint screen, MainWindow? except)
    {
        foreach (var w in _windows)
        {
            if (w == except || w.WindowState == WindowState.Minimized) continue;
            var p = w.PointToClient(screen);
            if (p.X >= 0 && p.Y >= 0 && p.X < w.Bounds.Width && p.Y < w.Bounds.Height) return w;
        }

        return null;
    }

    /// <summary>File → Exit: asks every window about unsaved documents, remembers all windows for the next start.</summary>
    public async void ExitAll()
    {
        foreach (var w in _windows.ToList())
        {
            if (!await w.ViewModel.ConfirmCloseAsync(hotExit: true)) return;
        }

        _exitSessions = _windows.Select(w => w.ViewModel.GetSession(withBackups: true)).ToList();
        IsExiting = true;
        foreach (var w in _windows.ToList()) w.Close();
    }

    private void OnClosed(MainWindow window)
    {
        var settings = AppHost.Settings;
        if (_windows.Count == 1)
        {
            settings.Session = _exitSessions ?? [window.ViewModel.GetSession(withBackups: true)];
            settings.Window = new WindowPlacement
            {
                X = window.Position.X,
                Y = window.Position.Y,
                Width = window.WindowState == WindowState.Normal ? window.Bounds.Width : settings.Window.Width,
                Height = window.WindowState == WindowState.Normal ? window.Bounds.Height : settings.Window.Height,
                Maximized = window.WindowState == WindowState.Maximized
            };
            settings.Save();
        }

        window.ViewModel.DisposeTabs();
        _windows.Remove(window);
    }
}
