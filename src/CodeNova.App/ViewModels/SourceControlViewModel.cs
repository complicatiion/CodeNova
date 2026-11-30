using System.Collections.ObjectModel;
using Avalonia.Threading;
using CodeNova.App.Localization;
using CodeNova.App.Services;
using CodeNova.App.Views;
using CodeNova.Core.Git;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CodeNova.App.ViewModels;

/// <summary>A changed file in the source control panel.</summary>
public sealed record ScmItem(GitFileStatus File, bool InStaged)
{
    public string Name => System.IO.Path.GetFileName(File.RelativePath);
    public string Folder => System.IO.Path.GetDirectoryName(File.RelativePath)?.Replace('\\', '/') ?? "";
    public string Letter => File.State switch
    {
        GitState.Added => "A",
        GitState.Deleted => "D",
        GitState.Renamed => "R",
        GitState.Untracked => "U",
        GitState.Conflict => "!",
        _ => "M"
    };
    public bool IsAdded => File.State is GitState.Added or GitState.Untracked;
    public bool IsDeleted => File.State == GitState.Deleted;
    public bool IsConflict => File.State == GitState.Conflict;
    public bool IsModified => !IsAdded && !IsDeleted && !IsConflict;
    public string Icon => FileIcons.For(Name);
}

/// <summary>
/// Source control of a window's folder: changes and staged files, stage / unstage, commit, pull / push, diff.
/// Uses the installed git; refreshes after saving, on window activation and when files change (debounced).
/// </summary>
public sealed partial class SourceControlViewModel : ObservableObject
{
    private readonly MainWindowViewModel _owner;
    private readonly DispatcherTimer _timer;
    private CancellationTokenSource? _cts;

    public SourceControlViewModel(MainWindowViewModel owner)
    {
        _owner = owner;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        _timer.Tick += async (_, _) =>
        {
            _timer.Stop();
            await RefreshAsync();
        };
    }

    public ObservableCollection<ScmItem> Staged { get; } = [];
    public ObservableCollection<ScmItem> Changes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRepo))]
    [NotifyPropertyChangedFor(nameof(NoRepo))]
    private string? _root;

    public bool HasRepo => Root is not null;
    public bool NoRepo => Root is null;
    public bool GitMissing => !Core.Git.GitRepo.IsAvailable;

    [ObservableProperty] private string _branch = "";
    [ObservableProperty] private string _syncText = "";
    [ObservableProperty] private string _commitMessage = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsClean))]
    private int _changeCount;

    public bool IsClean => ChangeCount == 0;
    [ObservableProperty] private bool _hasStaged;

    /// <summary>Something may have changed: refresh after a short pause.</summary>
    public void Schedule()
    {
        if (!GitService.Enabled) return;
        _timer.Stop();
        _timer.Start();
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (!GitService.Enabled)
        {
            Root = null;
            return;
        }

        Root = GitRepo.FindRoot(_owner.Explorer.RootPath ?? _owner.ActiveEditor?.Document.Path);
        if (Root is not { } root)
        {
            Staged.Clear();
            Changes.Clear();
            ChangeCount = 0;
            return;
        }

        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        GitStatus? status;
        try
        {
            status = await GitRepo.StatusAsync(root, cts.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or System.ComponentModel.Win32Exception)
        {
            return;
        }

        if (status is null || cts.IsCancellationRequested) return;
        Branch = status.Branch;
        SyncText = (status.Ahead, status.Behind) switch
        {
            (0, 0) => "",
            var (a, b) => (b > 0 ? $"↓{b} " : "") + (a > 0 ? $"↑{a}" : "")
        };
        Staged.Clear();
        Changes.Clear();
        foreach (var f in status.Files.OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            if (f.Staged) Staged.Add(new ScmItem(f, true));
            if (f.Unstaged || f.State == GitState.Untracked) Changes.Add(new ScmItem(f, false));
        }

        ChangeCount = status.Files.Count;
        HasStaged = Staged.Count > 0;
        GitService.SetStatus(root, status);
    }

    private async Task RunAsync(params string[] args)
    {
        if (Root is not { } root) return;
        IsBusy = true;
        try
        {
            var r = await GitRepo.RunAsync(root, args);
            var log = OutputLog.Channel("git", "Git");
            log.Append("> git " + string.Join(' ', args));
            if (r.Output.Length > 0) log.Append(r.Output.TrimEnd());
            if (r.Error.Length > 0) log.Append(r.Error.TrimEnd());
            if (!r.Ok)
            {
                _owner.ShowNotice(Loc.F("Git.Failed", args[0]));
                _owner.Panel.ShowChannel(log);
            }
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            _owner.ShowNotice(ex.Message);
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshAsync();
    }

    [RelayCommand]
    private Task Stage(ScmItem? item) => item is null ? Task.CompletedTask : RunAsync("add", "--", item.File.RelativePath);

    [RelayCommand]
    private Task Unstage(ScmItem? item) => item is null ? Task.CompletedTask : RunAsync("restore", "--staged", "--", item.File.RelativePath);

    [RelayCommand]
    private Task StageAll() => RunAsync("add", "-A");

    [RelayCommand]
    private Task UnstageAll() => RunAsync("restore", "--staged", ".");

    /// <summary>Throws away the changes of a file (asks first; untracked files go to the recycle bin).</summary>
    [RelayCommand]
    private async Task Discard(ScmItem? item)
    {
        if (item is null || _owner.Window is null) return;
        if (!await Dialogs.Confirm(_owner.Window, Loc.T("Git.DiscardTitle"), Loc.F("Git.DiscardText", item.File.RelativePath), Loc.T("Git.Discard"), "undo-2", danger: true))
            return;
        if (item.File.State == GitState.Untracked)
        {
            Platform.Shell.Delete(item.File.Path);
            await RefreshAsync();
        }
        else
        {
            await RunAsync("restore", "--", item.File.RelativePath);
        }
    }

    [RelayCommand]
    private async Task Commit()
    {
        var message = CommitMessage.Trim();
        if (message.Length == 0)
        {
            _owner.ShowNotice(Loc.T("Git.NoMessage"));
            return;
        }

        // Nothing staged: commit all changes of tracked files (like VS Code's "smart commit").
        if (!HasStaged) await RunAsync("add", "-u");
        await RunAsync("commit", "-m", message);
        CommitMessage = "";
    }

    [RelayCommand]
    private Task Pull() => RunAsync("pull", "--ff-only");

    [RelayCommand]
    private Task Push() => RunAsync("push");

    [RelayCommand]
    private async Task Open(ScmItem? item)
    {
        if (item is not null && File.Exists(item.File.Path)) await _owner.OpenPathAsync(item.File.Path);
    }

    /// <summary>Opens the change of a file as a read-only diff tab (staged: index vs HEAD; otherwise working tree vs index/HEAD).</summary>
    [RelayCommand]
    private async Task Diff(ScmItem? item)
    {
        if (item is null || Root is not { } root) return;
        string text;
        if (item.File.State == GitState.Untracked)
        {
            text = await File.ReadAllTextAsync(item.File.Path);
            text = string.Join('\n', text.Replace("\r\n", "\n").Split('\n').Select(l => "+" + l));
        }
        else
        {
            var args = item.InStaged
                ? new[] { "diff", "--no-color", "--cached", "--", item.File.RelativePath }
                : ["diff", "--no-color", "--", item.File.RelativePath];
            var r = await GitRepo.RunAsync(root, args);
            text = r.Output.Length > 0 ? r.Output : r.Error;
        }

        _owner.OpenTextTab($"{item.Name} ({(item.InStaged ? Loc.T("Git.Staged") : Loc.T("Git.WorkingTree"))})", text, "diff");
    }
}
