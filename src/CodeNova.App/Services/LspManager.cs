using System.Collections.ObjectModel;
using Avalonia.Threading;
using CodeNova.App.ViewModels;
using CodeNova.Core.Lsp;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CodeNova.App.Services;

/// <summary>State of one language server for the settings page.</summary>
public sealed partial class ServerStatus : ObservableObject
{
    public ServerStatus(ServerSpec spec) => Spec = spec;

    public ServerSpec Spec { get; }

    public string Name => Spec.Name;

    public string InstallHint => Spec.InstallHint;

    /// <summary>off, missing, starting, running, failed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    [NotifyPropertyChangedFor(nameof(IsMissing))]
    [NotifyPropertyChangedFor(nameof(IsFailed))]
    private string _state = "idle";

    [ObservableProperty]
    private string _detail = "";

    public bool IsRunning => State == "running";
    public bool IsMissing => State == "missing";
    public bool IsFailed => State == "failed";

    public bool Enabled
    {
        get => !AppHost.Settings.LspDisabled.Contains(Spec.Id, StringComparer.OrdinalIgnoreCase);
        set
        {
            AppHost.Settings.LspDisabled.RemoveAll(i => string.Equals(i, Spec.Id, StringComparison.OrdinalIgnoreCase));
            if (!value)
            {
                AppHost.Settings.LspDisabled.Add(Spec.Id);
                LspManager.StopServer(Spec.Id);
            }

            AppHost.Settings.Save();
            OnPropertyChanged();
        }
    }

    public string Command
    {
        get => AppHost.Settings.LspCommands.GetValueOrDefault(Spec.Id, "");
        set
        {
            if (string.IsNullOrWhiteSpace(value)) AppHost.Settings.LspCommands.Remove(Spec.Id);
            else AppHost.Settings.LspCommands[Spec.Id] = value.Trim();
            AppHost.Settings.Save();
            OnPropertyChanged();
        }
    }
}

/// <summary>
/// Language servers: one client per server and project root, started on demand when a document of its language opens
/// (none is shipped – see <see cref="ServerCatalog"/>). Keeps the server's copy of every open document in sync
/// (full text after a short pause), forwards diagnostics to <see cref="Problems"/> and serves the editor's requests.
/// </summary>
public static class LspManager
{
    private sealed class Tracked
    {
        public required DocumentModel Doc;
        public required LspClient Client;
        public required string Path;
        public int Version = 1;
        public DispatcherTimer? Timer;
    }

    private static readonly Dictionary<string, Task<LspClient?>> Clients = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, DateTime> FailedAt = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<DocumentModel, Tracked> Docs = [];

    private static readonly Dictionary<string, List<DateTime>> Restarts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Short message for the status bar (server crashed / restarted).</summary>
    public static event Action<string>? Notice;

    public static ObservableCollection<ServerStatus> Statuses { get; } = [.. ServerCatalog.All.Select(s => new ServerStatus(s))];

    private static ServerStatus StatusOf(ServerSpec spec) => Statuses.First(s => s.Spec.Id == spec.Id);

    private static OutputChannel Log => OutputLog.LanguageServers;

    /// <summary>Client serving a document, when it is tracked and its server runs.</summary>
    public static LspClient? ClientFor(DocumentModel doc) => Docs.TryGetValue(doc, out var t) && t.Client.IsOpen ? t.Client : null;

    /// <summary>Server copy of a document is current (pending changes sent now) – call before a request.</summary>
    public static async Task FlushAsync(DocumentModel doc)
    {
        if (!Docs.TryGetValue(doc, out var t) || t.Timer is not { IsEnabled: true }) return;
        t.Timer.Stop();
        await SendChange(t);
    }

    /// <summary>A document is shown in an editor: open it on its language server (started on first use).</summary>
    public static async void Track(DocumentModel doc)
    {
        try
        {
            await TrackAsync(doc);
        }
        catch (Exception ex)
        {
            Log.Append("CodeNova: " + ex.Message);
        }
    }

    private static async Task TrackAsync(DocumentModel doc)
    {
        if (Docs.TryGetValue(doc, out var existing))
        {
            // Same server still right (language unchanged)?
            if (existing.Client.Spec.LanguageIds.Contains(doc.Language.Id, StringComparer.OrdinalIgnoreCase) && existing.Path == doc.Path) return;
            Untrack(doc);
        }

        var settings = AppHost.Settings;
        if (!settings.LspEnabled || doc.Path is null || doc.IsLarge) return;
        var spec = ServerCatalog.ForLanguage(doc.Language.Id);
        if (spec is null || settings.LspDisabled.Contains(spec.Id, StringComparer.OrdinalIgnoreCase)) return;

        var root = RootFor(doc.Path, spec);
        var client = await GetClientAsync(spec, root);
        if (client is null || Docs.ContainsKey(doc) || doc.Path is null) return;

        var tracked = new Tracked { Doc = doc, Client = client, Path = doc.Path };
        Docs[doc] = tracked;
        doc.Document.TextChanged += OnTextChanged;
        await client.DidOpenAsync(tracked.Path, doc.Language.Id, tracked.Version, doc.Document.Text);
    }

    private static async Task<LspClient?> GetClientAsync(ServerSpec spec, string root)
    {
        var key = spec.Id + "|" + root;
        if (Clients.TryGetValue(key, out var task))
        {
            var c = await task;
            if (c is { IsOpen: true }) return c;
            Clients.Remove(key);
        }

        // A server that failed is not retried on every file open.
        if (FailedAt.TryGetValue(key, out var failed) && DateTime.UtcNow - failed < TimeSpan.FromSeconds(spec.TcpPort is null ? 300 : 20)) return null;

        task = StartAsync(spec, root, key);
        Clients[key] = task;
        return await task;
    }

    private static async Task<LspClient?> StartAsync(ServerSpec spec, string root, string key)
    {
        var status = StatusOf(spec);
        status.State = "starting";
        status.Detail = root;
        try
        {
            LspClient client;
            if (spec.TcpPort is not null)
            {
                Log.Append($"[{spec.Id}] connecting to 127.0.0.1:{AppHost.Settings.GodotLspPort} ({root})");
                client = await LspClient.ConnectAsync(spec, "127.0.0.1", AppHost.Settings.GodotLspPort, root);
            }
            else
            {
                var (exe, effective) = Resolve(spec);
                if (exe is null)
                {
                    status.State = "missing";
                    status.Detail = spec.InstallHint;
                    Log.Append($"[{spec.Id}] not installed – {spec.InstallHint}");
                    FailedAt[key] = DateTime.UtcNow;
                    return null;
                }

                Log.Append($"[{spec.Id}] starting {exe} {string.Join(' ', effective.Args)} ({root})");
                client = await LspClient.StartAsync(effective, exe, root);
            }

            client.Log += line => Log.Append($"[{spec.Id}] {line}");
            client.DiagnosticsPublished += (path, list) => Dispatcher.UIThread.Post(() =>
            {
                if (AppHost.Settings.ShowDiagnostics) Problems.SetLsp(path, list, spec.Id);
            });
            client.Closed += reason => Dispatcher.UIThread.Post(() => OnClosed(spec, key, client, reason));
            status.State = "running";
            status.Detail = root;
            FailedAt.Remove(key);
            return client;
        }
        catch (Exception ex)
        {
            status.State = spec.TcpPort is null ? "failed" : "missing";
            status.Detail = spec.TcpPort is null ? ex.Message : spec.InstallHint;
            Log.Append($"[{spec.Id}] {ex.Message}");
            FailedAt[key] = DateTime.UtcNow;
            return null;
        }
    }

    /// <summary>Executable and spec, honoring a command line set in the settings ("C:\tools\x.exe --stdio").</summary>
    private static (string? Exe, ServerSpec Spec) Resolve(ServerSpec spec)
    {
        if (AppHost.Settings.LspCommands.TryGetValue(spec.Id, out var line) && !string.IsNullOrWhiteSpace(line))
        {
            var parts = SplitCommandLine(line);
            if (parts.Count > 0)
            {
                var exe = File.Exists(parts[0]) ? parts[0] : ServerCatalog.FindExecutable(parts[0]);
                return (exe, spec with { Args = parts.Skip(1).ToList() });
            }
        }

        return (ServerCatalog.Find(spec), spec);
    }

    internal static List<string> SplitCommandLine(string line)
    {
        var parts = new List<string>();
        var sb = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var c in line)
        {
            if (c == '"') quoted = !quoted;
            else if (c == ' ' && !quoted)
            {
                if (sb.Length > 0) parts.Add(sb.ToString());
                sb.Clear();
            }
            else sb.Append(c);
        }

        if (sb.Length > 0) parts.Add(sb.ToString());
        return parts;
    }

    private static void OnClosed(ServerSpec spec, string key, LspClient client, string? reason)
    {
        if (Clients.TryGetValue(key, out var current) && current.IsCompletedSuccessfully && current.Result == client) Clients.Remove(key);
        var status = StatusOf(spec);
        // "running" means nobody asked it to stop: it crashed or quit.
        var unexpected = status.State == "running";
        if (unexpected)
        {
            status.State = "idle";
            status.Detail = reason ?? "";
        }

        Log.Append($"[{spec.Id}] stopped{(reason is null ? "" : ": " + reason)}");
        var gone = Docs.Where(d => d.Value.Client == client).ToList();
        foreach (var (doc, _) in gone) Untrack(doc, sendClose: false);
        Problems.ClearServer(gone.Select(g => Path.GetFullPath(g.Value.Path)));
        client.Dispose();
        if (!unexpected || gone.Count == 0 || !AppHost.Settings.LspEnabled) return;

        // Restart right away (at most 3 times in 5 minutes, then it stays off until "Restart language servers").
        if (!Restarts.TryGetValue(key, out var times)) Restarts[key] = times = [];
        times.RemoveAll(t => DateTime.UtcNow - t > TimeSpan.FromMinutes(5));
        if (times.Count >= 3)
        {
            status.State = "failed";
            status.Detail = reason ?? "";
            Notice?.Invoke(Localization.Loc.F("Lsp.GaveUp", spec.Name));
            return;
        }

        times.Add(DateTime.UtcNow);
        Notice?.Invoke(Localization.Loc.F("Lsp.Restarting", spec.Name));
        var docs = gone.Select(g => g.Key).ToList();
        DispatcherTimer.RunOnce(() =>
        {
            foreach (var d in docs)
            {
                if (d.Users > 0) Track(d);
            }
        }, TimeSpan.FromSeconds(2));
    }

    private static void OnTextChanged(object? sender, EventArgs e)
    {
        var tracked = Docs.Values.FirstOrDefault(t => ReferenceEquals(t.Doc.Document, sender));
        if (tracked is null) return;
        if (tracked.Timer is null)
        {
            tracked.Timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            tracked.Timer.Tick += async (_, _) =>
            {
                tracked.Timer.Stop();
                await SendChange(tracked);
            };
        }

        tracked.Timer.Stop();
        tracked.Timer.Start();
    }

    private static async Task SendChange(Tracked t)
    {
        if (!t.Client.IsOpen) return;
        try
        {
            await t.Client.DidChangeAsync(t.Path, ++t.Version, t.Doc.Document.Text);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or LspException)
        {
        }
    }

    public static async void OnSaved(DocumentModel doc)
    {
        if (!Docs.TryGetValue(doc, out var t)) return;
        if (t.Path != doc.Path)
        {
            // Saved under another name: reopen on the right server.
            Untrack(doc);
            Track(doc);
            return;
        }

        try
        {
            await FlushAsync(doc);
            await t.Client.DidSaveAsync(t.Path);
        }
        catch (Exception ex)
        {
            // A server that died while saving must never turn a save into a crash dialog.
            Log.Append("CodeNova: didSave – " + ex.Message);
        }
    }

    public static void Untrack(DocumentModel doc) => Untrack(doc, true);

    private static void Untrack(DocumentModel doc, bool sendClose)
    {
        if (!Docs.Remove(doc, out var t)) return;
        doc.Document.TextChanged -= OnTextChanged;
        t.Timer?.Stop();
        if (sendClose && t.Client.IsOpen) _ = t.Client.DidCloseAsync(t.Path).ContinueWith(_ => { }, TaskScheduler.Default);
        if (sendClose) Problems.SetLsp(t.Path, [], t.Client.Spec.Id);
    }

    public static void StopServer(string id)
    {
        foreach (var key in Clients.Keys.Where(k => k.StartsWith(id + "|", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var task = Clients[key];
            Clients.Remove(key);
            if (task.IsCompletedSuccessfully && task.Result is { } c) _ = c.ShutdownAsync();
        }

        var status = Statuses.FirstOrDefault(s => s.Spec.Id == id);
        if (status is not null) status.State = "idle";
    }

    /// <summary>Settings changed: stop everything; documents are opened again when their editors are shown.</summary>
    public static void RestartAll()
    {
        foreach (var s in ServerCatalog.All) StopServer(s.Id);
        FailedAt.Clear();
        Restarts.Clear();
        foreach (var doc in Docs.Keys.ToList())
        {
            Untrack(doc);
            if (AppHost.Settings.LspEnabled) Track(doc);
        }
    }

    public static void StopAll()
    {
        foreach (var task in Clients.Values)
        {
            if (task.IsCompletedSuccessfully && task.Result is { } c) c.Dispose();
        }

        Clients.Clear();
    }

    /// <summary>
    /// Project root for a file: the open workspace folder containing it, else the nearest folder with a project marker
    /// (project.godot for GDScript, .sln/.csproj for C#, package.json/tsconfig.json/.git), else the file's folder.
    /// </summary>
    public static string RootFor(string file, ServerSpec spec)
    {
        var full = Path.GetFullPath(file);
        string[] markers = spec.Id switch
        {
            "gdscript" => ["project.godot"],
            "csharp" => ["*.sln", "*.slnx", "*.csproj"],
            "python" => ["pyproject.toml", "setup.py", ".git"],
            _ => ["package.json", "tsconfig.json", "jsconfig.json", ".git"]
        };
        for (var dir = Path.GetDirectoryName(full); dir is not null; dir = Path.GetDirectoryName(dir))
        {
            try
            {
                if (markers.Any(m => m.Contains('*') ? Directory.EnumerateFiles(dir, m).Any() : File.Exists(Path.Combine(dir, m)) || Directory.Exists(Path.Combine(dir, m))))
                    return dir;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        foreach (var w in AppHost.Windows.All)
        {
            if (w.ViewModel.Explorer.RootPath is { } r && full.StartsWith(Path.GetFullPath(r), StringComparison.OrdinalIgnoreCase)) return r;
        }

        return Path.GetDirectoryName(full)!;
    }
}
