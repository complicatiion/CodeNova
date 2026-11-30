using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Text;
using Avalonia.Threading;
using CodeNova.App.Localization;
using CodeNova.App.Services;
using CodeNova.Core.Lsp;
using CodeNova.Core.Tasks;
using CodeNova.Platform.Terminal;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CodeNova.App.ViewModels;

/// <summary>A shell the integrated terminal can start.</summary>
public sealed record ShellOption(string Id, string Name, string Executable, IReadOnlyList<string> Args)
{
    public static IReadOnlyList<ShellOption> Available()
    {
        var list = new List<ShellOption>();
        if (OperatingSystem.IsWindows())
        {
            if (ServerCatalog.FindExecutable("pwsh") is { } pwsh) list.Add(new("pwsh", "PowerShell 7", pwsh, ["-NoLogo"]));
            var winPs = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            if (File.Exists(winPs)) list.Add(new("powershell", "Windows PowerShell", winPs, ["-NoLogo"]));
            list.Add(new("cmd", "Command Prompt", Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe", []));
            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            {
                var bash = Path.Combine(root, "Git", "bin", "bash.exe");
                if (root.Length > 0 && File.Exists(bash))
                {
                    list.Add(new("gitbash", "Git Bash", bash, ["--login", "-i"]));
                    break;
                }
            }
        }
        else
        {
            var shell = Environment.GetEnvironmentVariable("SHELL");
            if (!string.IsNullOrEmpty(shell) && File.Exists(shell)) list.Add(new("shell", Path.GetFileName(shell), shell, ["-l"]));
            foreach (var s in new[] { "/bin/bash", "/bin/zsh", "/bin/sh" })
            {
                if (File.Exists(s) && list.All(x => x.Executable != s)) list.Add(new(Path.GetFileName(s), Path.GetFileName(s), s, []));
            }
        }

        return list;
    }

    /// <summary>The shell from the settings, else the first available.</summary>
    public static ShellOption Default()
    {
        var all = Available();
        return all.FirstOrDefault(s => s.Id == AppHost.Settings.TerminalShell) ?? all.First();
    }
}

/// <summary>One integrated terminal (ConPTY on Windows).</summary>
public sealed partial class TerminalSessionViewModel : ObservableObject, IDisposable
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<byte[]> _incoming = new();
    private LocalProcessConnection? _connection;
    private int _feedQueued;
    private int _cols = 120;
    private int _rows = 30;

    public TerminalSessionViewModel(ShellOption shell, string cwd, int number)
    {
        Shell = shell;
        Cwd = cwd;
        _name = $"{number}: {shell.Name}";
        Emulator = new TerminalEmulator(_cols, _rows, 5000);
        Emulator.Response += bytes => _connection?.Send(bytes);
        Start();
    }

    public ShellOption Shell { get; }

    public string Cwd { get; }

    public TerminalEmulator Emulator { get; }

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private bool _isEnded;

    private void Start()
    {
        IsEnded = false;
        try
        {
            var c = new LocalProcessConnection(Shell.Executable, Shell.Args, workingDirectory: Directory.Exists(Cwd) ? Cwd : null);
            c.DataReceived += OnData;
            c.Closed += _ => Dispatcher.UIThread.Post(OnEnded);
            _connection = c;
            _ = c.ConnectAsync(_cols, _rows, CancellationToken.None).ContinueWith(t =>
            {
                if (t.Exception is { } ex) Dispatcher.UIThread.Post(() => Write($"\e[31m{ex.InnerException?.Message ?? ex.Message}\e[0m\r\n"));
            }, TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            Write($"\e[31m{ex.Message}\e[0m\r\n");
            IsEnded = true;
        }
    }

    private void OnData(byte[] data)
    {
        _incoming.Enqueue(data);
        if (Interlocked.Exchange(ref _feedQueued, 1) == 0) Dispatcher.UIThread.Post(Drain, DispatcherPriority.Render);
    }

    private void Drain()
    {
        Interlocked.Exchange(ref _feedQueued, 0);
        lock (Emulator.Sync)
        {
            while (_incoming.TryDequeue(out var chunk)) Emulator.Feed(chunk);
        }
    }

    private void Write(string text)
    {
        lock (Emulator.Sync) Emulator.Feed(text);
    }

    private void OnEnded()
    {
        if (IsEnded) return;
        IsEnded = true;
        Write($"\r\n\e[2m{Loc.T("Terminal.Ended")}\e[0m\r\n");
    }

    public void SendInput(byte[] data)
    {
        if (_connection?.IsConnected == true) _connection.Send(data);
        else if (IsEnded && data is [13]) Restart();
    }

    /// <summary>Types a command line into the shell (e.g. "Run in terminal").</summary>
    public void SendLine(string line) => SendInput(Encoding.UTF8.GetBytes(line + "\r"));

    public void OnResized(int cols, int rows)
    {
        _cols = cols;
        _rows = rows;
        _connection?.Resize(cols, rows);
    }

    public void Restart()
    {
        Stop();
        Write("\e[2J\e[H");
        Start();
    }

    private void Stop(bool now = false)
    {
        var c = _connection;
        _connection = null;
        if (c is null) return;
        c.DataReceived -= OnData;
        // Dispose kills the whole process tree (npm run dev, servers started in the shell …). When the window or app
        // closes it must happen right away – a background task may never run before the process exits.
        if (now) c.Dispose();
        else Task.Run(c.Dispose);
    }

    public void Dispose() => Stop(now: true);
}

/// <summary>Bottom panel of a window: Search, Problems, Output and Terminal.</summary>
public sealed partial class BottomPanelViewModel : ObservableObject
{
    private readonly MainWindowViewModel _owner;
    private readonly DispatcherTimer _problemsTimer;
    private int _terminalNumber;

    public BottomPanelViewModel(MainWindowViewModel owner)
    {
        _owner = owner;
        _problemsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _problemsTimer.Tick += (_, _) =>
        {
            _problemsTimer.Stop();
            RefreshProblems();
        };
        Problems.Changed += OnProblemsChanged;
        SelectedChannel = OutputLog.Channels.FirstOrDefault();
        OutputLog.Channels.CollectionChanged += OnChannelsChanged;
        Shells = ShellOption.Available();
    }

    /// <summary>search, problems, output, terminal.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearch))]
    [NotifyPropertyChangedFor(nameof(IsProblems))]
    [NotifyPropertyChangedFor(nameof(IsOutput))]
    [NotifyPropertyChangedFor(nameof(IsTerminal))]
    private string _tab = "search";

    public bool IsSearch => Tab == "search";
    public bool IsProblems => Tab == "problems";
    public bool IsOutput => Tab == "output";
    public bool IsTerminal => Tab == "terminal";

    // ---- Problems

    public ObservableCollection<ProblemItem> ProblemItems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrors))]
    private int _errorCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarnings))]
    private int _warningCount;

    [ObservableProperty]
    private bool _hasProblems;

    public bool HasErrors => ErrorCount > 0;

    public bool HasWarnings => WarningCount > 0;
    [ObservableProperty] private string _problemsFilter = "";

    partial void OnProblemsFilterChanged(string value) => RefreshProblems();

    private void OnProblemsChanged()
    {
        _problemsTimer.Stop();
        _problemsTimer.Start();
    }

    public void RefreshProblems()
    {
        var all = Problems.All.ToList();
        ErrorCount = all.Count(p => p.IsError);
        WarningCount = all.Count(p => p.IsWarning);
        var q = ProblemsFilter.Trim();
        ProblemItems.Clear();
        foreach (var p in all.Where(p => q.Length == 0 || p.Message.Contains(q, StringComparison.OrdinalIgnoreCase) || p.FileName.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(2000))
            ProblemItems.Add(p);
        HasProblems = ProblemItems.Count > 0;
    }

    [RelayCommand]
    private async Task OpenProblem(ProblemItem? item)
    {
        if (item is not null) await _owner.OpenAtLineAsync(item.Path, item.Line, item.Column);
    }

    // ---- Output

    public ObservableCollection<OutputChannel> Channels => OutputLog.Channels;

    [ObservableProperty]
    private OutputChannel? _selectedChannel;

    [ObservableProperty]
    private bool _followOutput = true;

    private void OnChannelsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SelectedChannel ??= OutputLog.Channels.FirstOrDefault();
    }

    public void ShowChannel(OutputChannel channel)
    {
        SelectedChannel = channel;
        Tab = "output";
        _owner.BottomPanelVisible = true;
    }

    [RelayCommand]
    private void ClearOutput() => SelectedChannel?.Clear();

    [RelayCommand]
    private async Task OpenOutputLine(OutputLine? line)
    {
        if (line?.Location is { } l) await _owner.OpenAtLineAsync(l.Path, l.Line, l.Column);
    }

    // ---- Terminal

    public IReadOnlyList<ShellOption> Shells { get; }

    public ObservableCollection<TerminalSessionViewModel> Terminals { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTerminal))]
    private TerminalSessionViewModel? _activeTerminal;

    public bool HasTerminal => ActiveTerminal is not null;

    [RelayCommand]
    private void NewTerminal(ShellOption? shell) => StartTerminal(shell);

    public TerminalSessionViewModel StartTerminal(ShellOption? shell = null)
    {
        var cwd = _owner.Explorer.RootPath ?? (_owner.ActiveEditor?.Document.Path is { } p ? Path.GetDirectoryName(p)! : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        var t = new TerminalSessionViewModel(shell ?? ShellOption.Default(), cwd, ++_terminalNumber);
        Terminals.Add(t);
        ActiveTerminal = t;
        Tab = "terminal";
        _owner.BottomPanelVisible = true;
        return t;
    }

    [RelayCommand]
    private void KillTerminal(TerminalSessionViewModel? t)
    {
        t ??= ActiveTerminal;
        if (t is null) return;
        var i = Terminals.IndexOf(t);
        Terminals.Remove(t);
        t.Dispose();
        ActiveTerminal = Terminals.Count == 0 ? null : Terminals[Math.Clamp(i, 0, Terminals.Count - 1)];
    }

    [RelayCommand]
    private void RestartTerminal() => ActiveTerminal?.Restart();

    /// <summary>Shows the terminal tab; starts a terminal when there is none.</summary>
    public void ShowTerminal()
    {
        Tab = "terminal";
        _owner.BottomPanelVisible = true;
        if (ActiveTerminal is null) StartTerminal();
    }

    public void Dispose()
    {
        Problems.Changed -= OnProblemsChanged;
        OutputLog.Channels.CollectionChanged -= OnChannelsChanged;
        foreach (var t in Terminals) t.Dispose();
        Terminals.Clear();
    }
}

/// <summary>Runs tasks (build, run, test) as processes; output goes to an Output channel with clickable file positions.</summary>
public sealed partial class TaskRunner : ObservableObject
{
    private readonly MainWindowViewModel _owner;
    private readonly Dictionary<TaskSpec, Process> _running = [];

    public TaskRunner(MainWindowViewModel owner) => _owner = owner;

    [ObservableProperty]
    private bool _isRunning;

    public IReadOnlyList<TaskSpec> Load()
    {
        var root = _owner.Explorer.RootPath;
        return root is null ? [] : TaskCatalog.Load(root, string.IsNullOrWhiteSpace(AppHost.Settings.GodotPath) ? null : AppHost.Settings.GodotPath);
    }

    public async Task RunAsync(TaskSpec task)
    {
        if (AppHost.Settings.SaveBeforeTask) await _owner.SaveAllDirtyAsync();
        if (_running.TryGetValue(task, out var old)) Kill(old);

        var channel = OutputLog.Channel("task:" + task.Label, Loc.F("Tasks.Channel", task.Label));
        channel.Clear();
        channel.BaseDirs.Clear();
        channel.BaseDirs.Add(task.Cwd);
        if (_owner.Explorer.RootPath is { } root && root != task.Cwd) channel.BaseDirs.Add(root);
        channel.GodotRoot = File.Exists(Path.Combine(task.Cwd, "project.godot")) ? task.Cwd : null;
        channel.ReportsProblems = true;
        _owner.Panel.ShowChannel(channel);
        channel.Append($"> {task.CommandLine}   ({task.Cwd})");

        var psi = new ProcessStartInfo
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = task.Cwd,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        // npm, yarn … are .cmd launchers on Windows: run through cmd.exe; anything else directly.
        var exe = Path.IsPathRooted(task.Command) ? task.Command : ServerCatalog.FindExecutable(task.Command) ?? task.Command;
        if (OperatingSystem.IsWindows() && Path.GetExtension(exe).ToLowerInvariant() is ".cmd" or ".bat")
        {
            psi.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            psi.ArgumentList.Add("/d");
            psi.ArgumentList.Add("/s");
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add(exe);
        }
        else
        {
            psi.FileName = exe;
        }

        foreach (var a in task.Args) psi.ArgumentList.Add(a);
        psi.Environment["FORCE_COLOR"] = "0";
        psi.Environment["NO_COLOR"] = "1";

        Process process;
        try
        {
            process = Process.Start(psi) ?? throw new InvalidOperationException(task.Command);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            channel.Append(Loc.F("Tasks.StartFailed", task.Command, ex.Message));
            return;
        }

        _running[task] = process;
        IsRunning = true;
        var watch = Stopwatch.StartNew();
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null) channel.Append(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null) channel.Append(e.Data);
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync();
        watch.Stop();
        int code;
        try
        {
            code = process.ExitCode;
        }
        catch (InvalidOperationException)
        {
            code = -1;
        }

        channel.Append(Loc.F("Tasks.Finished", code, watch.Elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture)));
        if (_running.TryGetValue(task, out var p) && p == process) _running.Remove(task);
        process.Dispose();
        IsRunning = _running.Count > 0;
    }

    public void StopAll()
    {
        foreach (var p in _running.Values.ToList()) Kill(p);
        _running.Clear();
        IsRunning = false;
    }

    private static void Kill(Process p)
    {
        try
        {
            if (!p.HasExited) p.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
        }
    }
}

/// <summary>Follows Unity's Editor.log (compiler errors with clickable positions) in an Output channel.</summary>
public static class UnityLog
{
    private static DispatcherTimer? _timer;
    private static long _position;
    private static string? _path;

    public static bool IsFollowing => _timer is not null;

    public static string DefaultPath()
    {
        if (!string.IsNullOrWhiteSpace(AppHost.Settings.UnityEditorLog)) return AppHost.Settings.UnityEditorLog;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Unity", "Editor", "Editor.log");
        if (OperatingSystem.IsMacOS()) return Path.Combine(home, "Library", "Logs", "Unity", "Editor.log");
        return Path.Combine(home, ".config", "unity3d", "Editor.log");
    }

    public static OutputChannel Follow(string? projectRoot)
    {
        var channel = OutputLog.Channel("unity", "Unity Editor.log");
        // Several windows (projects) can follow the log: relative paths resolve against each of their folders.
        if (projectRoot is not null && !channel.BaseDirs.Contains(projectRoot, StringComparer.OrdinalIgnoreCase)) channel.BaseDirs.Add(projectRoot);
        channel.ReportsProblems = true;
        _path = DefaultPath();
        if (_timer is not null) return channel;

        channel.Append(Loc.F("Unity.Following", _path));
        try
        {
            // Start with the tail of the current log.
            _position = File.Exists(_path) ? Math.Max(0, new FileInfo(_path).Length - 64 * 1024) : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _position = 0;
        }

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Poll(channel);
        _timer.Start();
        Poll(channel);
        return channel;
    }

    public static void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }

    private static void Poll(OutputChannel channel)
    {
        if (_path is null) return;
        try
        {
            if (!File.Exists(_path)) return;
            var length = new FileInfo(_path).Length;
            if (length < _position)
            {
                // Unity started again and truncated the log.
                _position = 0;
                channel.Clear();
            }

            if (length == _position) return;
            using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            fs.Position = _position;
            using var reader = new StreamReader(fs, Encoding.UTF8);
            var text = reader.ReadToEnd();
            _position = length;
            var lastBreak = text.LastIndexOf('\n');
            if (lastBreak < 0) return;
            _position = length - (Encoding.UTF8.GetByteCount(text) - Encoding.UTF8.GetByteCount(text[..(lastBreak + 1)]));
            channel.Append(text[..lastBreak].TrimEnd('\r'));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
