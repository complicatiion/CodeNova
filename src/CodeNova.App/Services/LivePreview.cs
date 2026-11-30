using System.Collections.Concurrent;
using Avalonia.Threading;
using CodeNova.App.ViewModels;
using CodeNova.Core.Web;

namespace CodeNova.App.Services;

/// <summary>
/// Live preview: one <see cref="LiveServer"/> per served folder, live edit (unsaved editor text is served after a short
/// pause while typing) and change notifications to every open preview – embedded tab or external browser.
/// The server runs on worker threads, so it never touches a TextDocument: it reads text snapshots taken on the UI thread.
/// </summary>
public static class LivePreview
{
    private static readonly Dictionary<string, LiveServer> Servers = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, string> Snapshots = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<DocumentModel> Pending = [];
    private static readonly HashSet<string> DiskPending = new(StringComparer.OrdinalIgnoreCase);
    private static DispatcherTimer? _timer;
    private static DispatcherTimer? _idleTimer;
    private static readonly Dictionary<LiveServer, DateTime> LastUsed = [];

    /// <summary>A file of a served folder was saved or changed on disk (external-host previews reload on it).</summary>
    public static event Action<string>? FileSaved;

    public static bool IsRunning => Servers.Count > 0;

    /// <summary>Above this size live edit is off for a document (the preview follows on save).</summary>
    public const int LiveEditMaxChars = 5_000_000;

    /// <summary>File types the preview can show directly.</summary>
    public static bool IsPage(string? path) => Path.GetExtension(path ?? "").ToLowerInvariant() is ".html" or ".htm" or ".svg" or ".xhtml";

    /// <summary>Server for a folder (started on first use).</summary>
    public static LiveServer ServerFor(string root)
    {
        var key = Path.GetFullPath(root);
        if (Servers.TryGetValue(key, out var server))
        {
            LastUsed[server] = DateTime.UtcNow;
            return server;
        }

        server = new LiveServer(key) { Overlay = path => Snapshots.TryGetValue(Path.GetFullPath(path), out var text) ? text : null };
        // Page console (console.log, errors) → Output panel, with clickable script positions.
        var channel = OutputLog.Channel("preview", Localization.Loc.T("Preview.Console"));
        if (!channel.BaseDirs.Contains(key, StringComparer.OrdinalIgnoreCase)) channel.BaseDirs.Add(key);
        server.ConsoleMessage += (level, text) => channel.Append($"[{level}] {text}");
        // Alt+click in the preview → open the element's source.
        server.AnnotateSource = AppHost.Settings.PreviewClickToSource;
        server.GotoRequested += (file, line, col) => Dispatcher.UIThread.Post(async () =>
        {
            var window = AppHost.Windows.Active ?? AppHost.Windows.All.FirstOrDefault();
            if (window is null) return;
            await window.ViewModel.OpenAtLineAsync(file, line, col);
            window.Activate();
        });
        Servers[key] = server;
        LastUsed[server] = DateTime.UtcNow;
        if (_idleTimer is null)
        {
            _idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            _idleTimer.Tick += (_, _) => StopIdle();
            _idleTimer.Start();
        }

        return server;
    }

    /// <summary>Settings changed: click-to-source on or off for running servers (takes effect on the next page load).</summary>
    public static void ApplySettings()
    {
        foreach (var server in Servers.Values) server.AnnotateSource = AppHost.Settings.PreviewClickToSource;
    }

    /// <summary>
    /// Stops servers nobody uses: no preview tab in any window shows them and no browser is connected (after a grace
    /// period, so a browser that was just opened can connect first).
    /// </summary>
    public static void StopIdle()
    {
        var used = AppHost.Windows.All.SelectMany(w => w.ViewModel.AllTabs.OfType<PreviewTabViewModel>()).Select(p => p.Server).OfType<LiveServer>().ToHashSet();
        foreach (var (key, server) in Servers.ToList())
        {
            if (used.Contains(server) || server.ClientCount > 0) continue;
            if (LastUsed.TryGetValue(server, out var t) && DateTime.UtcNow - t < TimeSpan.FromSeconds(90)) continue;
            Servers.Remove(key);
            LastUsed.Remove(server);
            server.Dispose();
        }

        if (Servers.Count == 0)
        {
            Snapshots.Clear();
            _idleTimer?.Stop();
            _idleTimer = null;
        }
    }

    /// <summary>External host configured for a folder (e.g. a WEBit site): the preview shows that URL instead of the built-in server.</summary>
    public static Uri? ExternalHostFor(string root)
    {
        var full = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        foreach (var (folder, url) in AppHost.Settings.PreviewHosts)
        {
            if (string.Equals(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar), full, StringComparison.OrdinalIgnoreCase) &&
                Uri.TryCreate(url.EndsWith('/') ? url : url + "/", UriKind.Absolute, out var uri))
                return uri;
        }

        return null;
    }

    /// <summary>URL of a file on an external host: the path relative to the folder, appended to the host URL.</summary>
    public static Uri ExternalUrlFor(Uri host, string root, string? file)
    {
        if (file is null || !Path.GetFullPath(file).StartsWith(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase)) return host;
        var ext = Path.GetExtension(file).ToLowerInvariant();
        if (ext is not (".html" or ".htm" or ".php" or ".svg")) return host;
        var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
        return new Uri(host, string.Join('/', rel.Split('/').Select(Uri.EscapeDataString)));
    }

    /// <summary>Folder to serve for a file: the workspace folder when the file is inside it, otherwise the file's folder.</summary>
    public static string RootFor(string? file, string? workspace)
    {
        if (workspace is not null && (file is null || Path.GetFullPath(file).StartsWith(Path.GetFullPath(workspace), StringComparison.OrdinalIgnoreCase)))
            return workspace;
        return file is null ? Environment.CurrentDirectory : Path.GetDirectoryName(Path.GetFullPath(file))!;
    }

    /// <summary>Start page: the HTML file itself, otherwise the folder (index.html or a listing).</summary>
    public static Uri UrlFor(LiveServer server, string? file) =>
        file is not null && IsPage(file) && server.UrlFor(file) is { } url ? url : server.BaseUri;

    /// <summary>Called for every text change of a document; coalesced and sent after the configured pause.</summary>
    public static void OnTextChanged(DocumentModel doc)
    {
        if (!IsRunning || doc.Path is null || !AppHost.Settings.PreviewWhileTyping) return;
        // Copying megabytes of text after every pause would make typing sluggish: huge files update on save.
        if (doc.IsLarge || doc.Document.TextLength > LiveEditMaxChars) return;
        Pending.Add(doc);
        Schedule();
    }

    private static void Schedule()
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer();
            _timer.Tick += (_, _) => Flush();
        }

        _timer.Interval = TimeSpan.FromMilliseconds(AppHost.Settings.PreviewDelayMs);
        _timer.Stop();
        _timer.Start();
    }

    private static void Flush()
    {
        _timer?.Stop();
        foreach (var doc in Pending.ToList())
        {
            if (doc.Path is not { } path) continue;
            if (doc.IsDirty) Snapshots[Path.GetFullPath(path)] = doc.Document.Text;
            else Snapshots.TryRemove(Path.GetFullPath(path), out _);
            Notify(path);
        }

        Pending.Clear();
        foreach (var path in DiskPending) Notify(path);
        DiskPending.Clear();
    }

    /// <summary>After saving or reloading: the file on disk is current again.</summary>
    public static void OnSaved(DocumentModel doc)
    {
        if (doc.Path is not { } path) return;
        FileSaved?.Invoke(path);
        Snapshots.TryRemove(Path.GetFullPath(path), out _);
        Pending.Remove(doc);
        if (IsRunning) Notify(path);
    }

    /// <summary>A document was closed without saving: serve the file from disk again.</summary>
    public static void OnClosed(DocumentModel doc)
    {
        if (doc.Path is not { } path) return;
        Pending.Remove(doc);
        if (Snapshots.TryRemove(Path.GetFullPath(path), out _) && IsRunning) Notify(path);
    }

    /// <summary>Files changed by other programs (explorer watcher) refresh the preview too.</summary>
    public static void OnFileChangedOnDisk(string path)
    {
        FileSaved?.Invoke(path);
        CssClassIndex.Invalidate(path);
        if (!IsRunning || Snapshots.ContainsKey(Path.GetFullPath(path))) return;
        DiskPending.Add(path);
        Schedule();
    }

    private static void Notify(string path)
    {
        foreach (var server in Servers.Values)
        {
            if (server.Contains(path)) server.NotifyChanged(path);
        }
    }

    public static void Reload(LiveServer server) => server.Send("reload");

    public static void StopAll()
    {
        foreach (var s in Servers.Values) s.Dispose();
        Servers.Clear();
        LastUsed.Clear();
        _idleTimer?.Stop();
        _idleTimer = null;
        Snapshots.Clear();
    }
}
