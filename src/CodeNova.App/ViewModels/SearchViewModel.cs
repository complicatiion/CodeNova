using System.Collections.ObjectModel;
using System.Diagnostics;
using CodeNova.App.Localization;
using CodeNova.App.Services;
using CodeNova.App.Views;
using CodeNova.Core.Files;
using CodeNova.Core.Search;
using CodeNova.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CodeNova.App.ViewModels;

/// <summary>Result line in the bottom panel.</summary>
public sealed partial class SearchLineResult(SearchFileResult file, LineMatch match) : ObservableObject
{
    public SearchFileResult File { get; } = file;
    public LineMatch Match { get; } = match;

    /// <summary>What the hit becomes with "Replace all" (null while the replace row is closed).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReplacement))]
    private string? _replacement;

    public bool HasReplacement => Replacement is not null;
    public string Location => $"{Match.Line}:{Match.Column}";
    public string Before => Match.Preview[..Math.Min(Match.PreviewStart, Match.Preview.Length)];
    public string Hit => Match.Preview.Substring(Math.Min(Match.PreviewStart, Match.Preview.Length), Math.Min(Match.Length, Math.Max(0, Match.Preview.Length - Match.PreviewStart)));
    public string After => Match.PreviewStart + Match.Length < Match.Preview.Length ? Match.Preview[(Match.PreviewStart + Match.Length)..] : "";
}

/// <summary>File node in the results: relative path and its hits.</summary>
public sealed partial class SearchFileResult : ObservableObject
{
    public SearchFileResult(string path, string relative, IEnumerable<LineMatch> matches)
    {
        Path = path;
        Relative = relative;
        foreach (var m in matches) Lines.Add(new SearchLineResult(this, m));
    }

    public string Path { get; }
    public string Relative { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Relative) ?? "";
    public ObservableCollection<SearchLineResult> Lines { get; } = [];
    public int Count => Lines.Count;

    public void RaiseCount() => OnPropertyChanged(nameof(Count));

    /// <summary>State of the file when it was searched (write time on disk, or the editor text) – Replace all skips files changed since.</summary>
    public string Stamp { get; init; } = "";

    public static string StampOf(string path)
    {
        if (DocumentManager.Find(path) is { } doc) return "doc:" + doc.Document.TextLength + ":" + doc.Document.Text.GetHashCode();
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? "disk:" + info.LastWriteTimeUtc.Ticks + ":" + info.Length : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    [ObservableProperty]
    private bool _isExpanded = true;
}

/// <summary>Find / replace in files of the workspace folder (bottom panel).</summary>
public sealed partial class SearchViewModel : ObservableObject
{
    private readonly MainWindowViewModel _owner;
    private CancellationTokenSource? _cts;

    public SearchViewModel(MainWindowViewModel owner) => _owner = owner;

    public ObservableCollection<SearchFileResult> Results { get; } = [];

    [ObservableProperty] private string _query = "";
    [ObservableProperty] private string _replacement = "";
    [ObservableProperty] private bool _matchCase;
    [ObservableProperty] private bool _wholeWord;
    [ObservableProperty] private bool _useRegex;
    [ObservableProperty] private string _include = "";
    [ObservableProperty] private string _exclude = "";
    [ObservableProperty] private bool _showReplace;
    [ObservableProperty] private bool _showFilters;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _hasError;

    private System.Text.RegularExpressions.Regex? _lastRegex;

    partial void OnReplacementChanged(string value) => UpdatePreviews();

    partial void OnShowReplaceChanged(bool value) => UpdatePreviews();

    /// <summary>Shows next to every hit what it becomes (replace row open).</summary>
    private void UpdatePreviews()
    {
        foreach (var file in Results)
        {
            foreach (var line in file.Lines)
                line.Replacement = ShowReplace && _lastRegex is { } re ? TextSearch.PreviewReplacement(line.Hit, re, Replacement, UseRegex) : null;
        }
    }

    /// <summary>Removes a hit from the results – "Replace all" leaves it alone.</summary>
    [RelayCommand]
    private void Dismiss(object? item)
    {
        switch (item)
        {
            case SearchLineResult line:
                line.File.Lines.Remove(line);
                line.File.RaiseCount();
                if (line.File.Lines.Count == 0) Results.Remove(line.File);
                break;
            case SearchFileResult file:
                Results.Remove(file);
                break;
        }

        Summary = Results.Count == 0 ? Loc.T("Search.None") : Loc.F("Search.Kept", TotalMatches, Results.Count);
    }

    /// <summary>Raised to move the keyboard focus into the search box.</summary>
    public event Action? FocusRequested;

    public void RequestFocus() => FocusRequested?.Invoke();

    private int TotalMatches => Results.Sum(r => r.Count);

    [RelayCommand]
    private async Task Run()
    {
        CancelSearch();
        Results.Clear();
        HasError = false;
        if (string.IsNullOrEmpty(Query))
        {
            Summary = "";
            return;
        }

        var root = _owner.Explorer.RootPath;
        if (root is null)
        {
            Summary = Loc.T("Search.NoFolder");
            HasError = true;
            return;
        }

        var regex = TextSearch.BuildRegex(new SearchOptions(Query, MatchCase, WholeWord, UseRegex), out var error);
        if (regex is null)
        {
            Summary = Loc.F("Search.BadPattern", error);
            HasError = true;
            return;
        }

        _lastRegex = regex;
        var settings = AppHost.Settings;
        var filter = new PathFilter(Include, Exclude, settings.SearchSkipFolders);
        var cts = new CancellationTokenSource();
        _cts = cts;
        IsBusy = true;
        Summary = Loc.T("Search.Running");
        var watch = Stopwatch.StartNew();
        try
        {
            await foreach (var file in TextSearch.FindInFilesAsync(root, regex, filter, settings.SearchMaxFileMb * 1024L * 1024L, cts.Token))
            {
                var hits = file.Matches;
                // Unsaved changes in an open editor count, not the file on disk.
                if (DocumentManager.Find(file.Path) is { IsDirty: true } doc) hits = TextSearch.FindInText(doc.Document.Text, regex);
                if (hits.Count == 0) continue;
                var result = new SearchFileResult(file.Path, file.RelativePath, hits) { IsExpanded = Results.Count < 50, Stamp = SearchFileResult.StampOf(file.Path) };
                if (ShowReplace)
                {
                    foreach (var line in result.Lines) line.Replacement = TextSearch.PreviewReplacement(line.Hit, regex, Replacement, UseRegex);
                }

                Results.Add(result);
                Summary = Loc.F("Search.Progress", TotalMatches, Results.Count);
                if (TotalMatches > 20_000)
                {
                    cts.Cancel();
                    break;
                }
            }

            Summary = Results.Count == 0 ? Loc.T("Search.None") : Loc.F("Search.Done", TotalMatches, Results.Count, watch.Elapsed.TotalSeconds.ToString("0.0"));
        }
        catch (OperationCanceledException)
        {
            Summary = Loc.F("Search.Stopped", TotalMatches, Results.Count);
        }
        finally
        {
            IsBusy = false;
            if (_cts == cts) _cts = null;
            cts.Dispose();
        }
    }

    [RelayCommand]
    public void CancelSearch()
    {
        try
        {
            _cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Collapse button in the panel header.</summary>
    [RelayCommand]
    private void Hide()
    {
        _owner.BottomPanelVisible = false;
        _owner.ActiveEditor?.Focus();
    }

    [RelayCommand]
    private void Clear()
    {
        CancelSearch();
        Results.Clear();
        Summary = "";
        HasError = false;
    }

    [RelayCommand]
    private void ToggleExpandAll()
    {
        var expand = Results.Any(r => !r.IsExpanded);
        foreach (var r in Results) r.IsExpanded = expand;
    }

    [RelayCommand]
    private async Task OpenResult(object? item)
    {
        switch (item)
        {
            case SearchLineResult line:
                await _owner.OpenAtAsync(line.File.Path, line.Match.Offset, line.Match.Length);
                break;
            case SearchFileResult file:
                file.IsExpanded = !file.IsExpanded;
                break;
        }
    }

    [RelayCommand]
    private async Task ReplaceAll()
    {
        if (Results.Count == 0 || _owner.Window is null || IsBusy) return;
        var regex = TextSearch.BuildRegex(new SearchOptions(Query, MatchCase, WholeWord, UseRegex), out _);
        if (regex is null) return;
        var files = Results.ToList();
        if (!await Dialogs.Confirm(_owner.Window, Loc.T("Search.ReplaceTitle"), Loc.F("Search.ReplaceConfirm", TotalMatches, files.Count, Replacement), Loc.T("Search.ReplaceAll"), "replace-all", danger: true))
            return;

        int replaced = 0, failed = 0, skipped = 0;
        foreach (var file in files)
        {
            // Changed since the search (edited here or by another program): the offsets no longer fit.
            if (file.Stamp.Length > 0 && SearchFileResult.StampOf(file.Path) != file.Stamp)
            {
                skipped++;
                continue;
            }

            try
            {
                // Only the hits still in the list (removed ones are kept as they are).
                var offsets = file.Lines.Select(l => l.Match.Offset).ToHashSet();
                if (DocumentManager.Find(file.Path) is { } doc)
                {
                    // Open document: change the editor text (undoable), the user saves.
                    var text = doc.Document.Text;
                    var result = TextSearch.ReplaceAt(text, regex, Replacement, UseRegex, offsets, out var n);
                    if (n > 0) doc.Document.Replace(0, doc.Document.TextLength, result);
                    replaced += n;
                }
                else
                {
                    var loaded = TextFile.Load(file.Path);
                    var result = TextSearch.ReplaceAt(loaded.Text, regex, Replacement, UseRegex, offsets, out var n);
                    if (n > 0) TextFile.Save(file.Path, result, loaded.Encoding);
                    replaced += n;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
            }
        }

        Results.Clear();
        Summary = failed == 0 ? Loc.F("Search.Replaced", replaced) : Loc.F("Search.ReplacedFailed", replaced, failed);
        if (skipped > 0)
        {
            Summary += " " + Loc.F("Search.ReplacedSkipped", skipped);
            await Dialogs.Info(_owner.Window, Loc.T("Search.ReplaceTitle"), Loc.F("Search.SkippedInfo", skipped));
        }
    }
}
