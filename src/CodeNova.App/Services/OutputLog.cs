using System.Collections.ObjectModel;
using Avalonia.Threading;
using CodeNova.Core.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CodeNova.App.Services;

/// <summary>One line of output; file positions in it ("Foo.cs(12,5)", "app.ts:3:1", "res://x.gd:7") are clickable.</summary>
public sealed record OutputLine(string Text, FileLocation? Location, ProblemSeverity Severity)
{
    public bool HasLocation => Location is not null;
    public bool IsError => Severity == ProblemSeverity.Error && Location is not null;
    public bool IsWarning => Severity == ProblemSeverity.Warning && Location is not null;
}

/// <summary>An output channel: language servers, a task, the Unity Editor.log …</summary>
public sealed partial class OutputChannel : ObservableObject
{
    public const int MaxLines = 5000;

    public OutputChannel(string id, string name)
    {
        Id = id;
        _name = name;
    }

    public string Id { get; }

    [ObservableProperty]
    private string _name;

    /// <summary>Folders relative paths in the output are resolved against.</summary>
    public List<string> BaseDirs { get; } = [];

    /// <summary>Root of a Godot project (res:// paths).</summary>
    public string? GodotRoot { get; set; }

    /// <summary>Problems found in this channel's output feed the Problems panel.</summary>
    public bool ReportsProblems { get; set; }

    public ObservableCollection<OutputLine> Lines { get; } = [];

    public event Action<OutputLine>? LineAdded;

    /// <summary>Thread-safe append (tasks and servers write from worker threads).</summary>
    public void Append(string text)
    {
        if (Dispatcher.UIThread.CheckAccess()) Add(text);
        else Dispatcher.UIThread.Post(() => Add(text));
    }

    private void Add(string text)
    {
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = StripAnsi(raw);
            var locations = BaseDirs.Count > 0 || GodotRoot is not null ? Locations.Find(line, BaseDirs, GodotRoot) : [];
            var loc = locations.FirstOrDefault();
            var entry = new OutputLine(line, loc, loc?.Severity ?? ProblemSeverity.Info);
            Lines.Add(entry);
            if (Lines.Count > MaxLines) Lines.RemoveAt(0);
            if (ReportsProblems && loc is not null && loc.Severity != ProblemSeverity.Info) Problems.AddFromOutput(Id, loc);
            LineAdded?.Invoke(entry);
        }
    }

    public void Clear()
    {
        Lines.Clear();
        Problems.ClearOutput(Id);
    }

    private static string StripAnsi(string s) =>
        s.Contains('\u001b') ? System.Text.RegularExpressions.Regex.Replace(s, @"\x1B\[[0-9;?]*[ -/]*[@-~]", "") : s;
}

/// <summary>All output channels of the process (shown in every window's Output panel).</summary>
public static class OutputLog
{
    public static ObservableCollection<OutputChannel> Channels { get; } = [];

    public static event Action<OutputChannel>? Revealed;

    public static OutputChannel Channel(string id, string name)
    {
        var existing = Channels.FirstOrDefault(c => c.Id == id);
        if (existing is not null) return existing;
        var channel = new OutputChannel(id, name);
        Channels.Add(channel);
        return channel;
    }

    /// <summary>Asks the active window to show this channel in the Output panel.</summary>
    public static void Reveal(OutputChannel channel) => Revealed?.Invoke(channel);

    public static OutputChannel LanguageServers => Channel("lsp", "Language servers");
}

/// <summary>A problem: from a language server or from task output.</summary>
public sealed record ProblemItem(string Path, int Line, int Column, ProblemSeverity Severity, string Message, string Source)
{
    public string FileName => System.IO.Path.GetFileName(Path);
    public string Position => $"{Line}:{Column}";
    public bool IsError => Severity == ProblemSeverity.Error;
    public bool IsWarning => Severity == ProblemSeverity.Warning;
    public bool IsInfo => Severity == ProblemSeverity.Info;
}

/// <summary>Problems of all files: language server diagnostics (per file) and problems parsed from task output (per channel).</summary>
public static class Problems
{
    private static readonly Dictionary<string, List<ProblemItem>> Lsp = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, List<ProblemItem>> Output = [];

    public static event Action? Changed;

    /// <summary>Diagnostics of one file changed (editors redraw their squiggles).</summary>
    public static event Action<string>? FileChanged;

    public static IEnumerable<ProblemItem> All => Lsp.Values.SelectMany(l => l).Concat(Output.Values.SelectMany(l => l))
        .OrderBy(p => p.Severity).ThenBy(p => p.Path, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Line);

    public static int ErrorCount => All.Count(p => p.IsError);

    public static int WarningCount => All.Count(p => p.IsWarning);

    public static IReadOnlyList<Core.Lsp.LspDiagnostic> ForFile(string path) =>
        Diagnostics.TryGetValue(System.IO.Path.GetFullPath(path), out var d) ? d : [];

    private static readonly Dictionary<string, IReadOnlyList<Core.Lsp.LspDiagnostic>> Diagnostics = new(StringComparer.OrdinalIgnoreCase);

    public static void SetLsp(string path, IReadOnlyList<Core.Lsp.LspDiagnostic> diagnostics, string source)
    {
        path = System.IO.Path.GetFullPath(path);
        Diagnostics[path] = diagnostics;
        if (diagnostics.Count == 0) Lsp.Remove(path);
        else
            Lsp[path] = diagnostics.Select(d => new ProblemItem(path, d.Range.Start.Line + 1, d.Range.Start.Character + 1,
                d.Severity switch
                {
                    Core.Lsp.DiagnosticSeverity.Error => ProblemSeverity.Error,
                    Core.Lsp.DiagnosticSeverity.Warning => ProblemSeverity.Warning,
                    _ => ProblemSeverity.Info
                }, d.Message, d.Source ?? source)).ToList();
        FileChanged?.Invoke(path);
        Changed?.Invoke();
    }

    public static void ClearServer(IEnumerable<string> paths)
    {
        foreach (var p in paths.ToList())
        {
            Diagnostics.Remove(p);
            Lsp.Remove(p);
            FileChanged?.Invoke(p);
        }

        Changed?.Invoke();
    }

    public static void AddFromOutput(string channel, FileLocation loc)
    {
        if (!Output.TryGetValue(channel, out var list)) Output[channel] = list = [];
        if (list.Any(p => p.Path == loc.Path && p.Line == loc.Line && p.Message == loc.Message)) return;
        list.Add(new ProblemItem(loc.Path, loc.Line, loc.Column, loc.Severity, loc.Message, channel));
        Changed?.Invoke();
    }

    public static void ClearOutput(string channel)
    {
        if (Output.Remove(channel)) Changed?.Invoke();
    }
}
