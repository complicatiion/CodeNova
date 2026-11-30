using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using CodeNova.App.Editor;
using CodeNova.App.Localization;
using CodeNova.App.Services;
using CodeNova.App.Views;
using CodeNova.Core.Settings;
using CodeNova.Core.Text;
using CodeNova.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CodeNova.App.ViewModels;

/// <summary>One CodeNova window: workspace folder, editor groups (split view), side bar, bottom panel and status bar.</summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private EditorTabViewModel? _statusTab;

    public MainWindowViewModel()
    {
        Primary = new EditorGroupViewModel(this) { IsActive = true };
        Groups.Add(Primary);
        ActiveGroup = Primary;
        Explorer = new ExplorerViewModel(this);
        Scm = new SourceControlViewModel(this);
        Outline = new OutlineViewModel(this);
        Search = new SearchViewModel(this);
        Panel = new BottomPanelViewModel(this);
        Panel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(BottomPanelViewModel.Tab)) return;
            OnPropertyChanged(nameof(SearchShown));
            OnPropertyChanged(nameof(TerminalShown));
        };
        Tasks = new TaskRunner(this);
        SidebarVisible = AppHost.Settings.SidebarVisible;
        _revealChannel = channel =>
        {
            if (Window?.IsActive == true || AppHost.Windows.All.Count == 1) Panel.ShowChannel(channel);
        };
        OutputLog.Revealed += _revealChannel;
        _noticeHandler = ShowNotice;
        LspManager.Notice += _noticeHandler;
        _savedHandler = _ => Scm.Schedule();
        DocumentModel.Saved += _savedHandler;
        _updateHandler = () =>
        {
            UpdateAvailable = UpdateService.HasUpdate;
            UpdateVersion = UpdateService.Latest?.Version.ToString(3) ?? "";
        };
        UpdateService.Changed += _updateHandler;
        Loc.LanguageChanged += OnUiLanguageChanged;
    }

    private void OnUiLanguageChanged()
    {
        UpdateStatus();
        UpdateTitle();
    }

    /// <summary>The window, for dialogs and pickers.</summary>
    public Window? Window { get; set; }

    public ObservableCollection<EditorGroupViewModel> Groups { get; } = [];

    public EditorGroupViewModel Primary { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSplit))]
    private EditorGroupViewModel? _secondary;

    public bool IsSplit => Secondary is not null;

    /// <summary>Second group below the first instead of to its right.</summary>
    [ObservableProperty]
    private bool _splitDown;

    [ObservableProperty]
    private EditorGroupViewModel _activeGroup;

    public ExplorerViewModel Explorer { get; }

    public SearchViewModel Search { get; }

    /// <summary>Git: changes, stage, commit.</summary>
    public SourceControlViewModel Scm { get; }

    /// <summary>Symbols of the active file (side bar).</summary>
    public OutlineViewModel Outline { get; }

    /// <summary>Bottom panel: Search, Problems, Output, Terminal.</summary>
    public BottomPanelViewModel Panel { get; }

    public TaskRunner Tasks { get; }

    private readonly Action<OutputChannel> _revealChannel;
    private readonly Action<string> _noticeHandler;
    private readonly Action<DocumentModel> _savedHandler;
    private readonly Action _updateHandler;

    /// <summary>A newer release was found (opt-in check): status bar button to the update card.</summary>
    [ObservableProperty]
    private bool _updateAvailable;

    [ObservableProperty]
    private string _updateVersion = "";
    private Avalonia.Threading.DispatcherTimer? _noticeTimer;

    /// <summary>Short message in the status bar (language server restarted, hot exit restored …), hides after a few seconds.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private string _notice = "";

    public bool HasNotice => Notice.Length > 0;

    public void ShowNotice(string text)
    {
        Notice = text;
        _noticeTimer?.Stop();
        _noticeTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _noticeTimer.Tick += (_, _) =>
        {
            _noticeTimer?.Stop();
            Notice = "";
        };
        _noticeTimer.Start();
    }

    [ObservableProperty]
    private bool _sidebarVisible;

    /// <summary>explorer, scm or extensions.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowExplorerPanel))]
    [NotifyPropertyChangedFor(nameof(ShowScmPanel))]
    [NotifyPropertyChangedFor(nameof(ShowExtensionsPanel))]
    [NotifyPropertyChangedFor(nameof(ShowOutlinePanel))]
    private string _sidebarMode = "explorer";

    partial void OnSidebarModeChanged(string value)
    {
        if (value == "scm") _ = Scm.RefreshAsync();
        Outline.IsActive = value == "outline";
    }

    public bool ShowOutlinePanel => SidebarMode == "outline";
    public bool ShowExplorerPanel => SidebarMode == "explorer";

    // Activity bar buttons (settings); hidden panels stay reachable via menu and shortcuts.
    public bool ActivityExplorer => AppHost.Settings.ActivityExplorer;
    public bool ActivityOutline => AppHost.Settings.ActivityOutline;
    public bool ActivitySearch => AppHost.Settings.ActivitySearch;
    public bool ActivityTerminal => AppHost.Settings.ActivityTerminal;
    public bool ActivityScm => AppHost.Settings.ActivityScm;
    public bool ActivityExtensions => AppHost.Settings.ActivityExtensions;

    public void RefreshActivityBar()
    {
        foreach (var n in new[] { nameof(ActivityExplorer), nameof(ActivityOutline), nameof(ActivitySearch), nameof(ActivityTerminal), nameof(ActivityScm), nameof(ActivityExtensions) })
            OnPropertyChanged(n);
    }
    public bool ShowScmPanel => SidebarMode == "scm";
    public bool ShowExtensionsPanel => SidebarMode == "extensions";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SearchShown))]
    [NotifyPropertyChangedFor(nameof(TerminalShown))]
    private bool _bottomPanelVisible;

    /// <summary>Activity bar highlights.</summary>
    public bool SearchShown => BottomPanelVisible && Panel.IsSearch;

    public bool TerminalShown => BottomPanelVisible && Panel.IsTerminal;

    [ObservableProperty]
    private string _windowTitle = "CodeNova";

    // ---- Status bar
    [ObservableProperty] private bool _hasEditor;
    [ObservableProperty] private string _caretText = "";
    [ObservableProperty] private string _selectionText = "";
    [ObservableProperty] private string _encodingText = "";
    [ObservableProperty] private string _lineEndingText = "";
    [ObservableProperty] private string _languageText = "";
    [ObservableProperty] private string _indentText = "";
    [ObservableProperty] private bool _isLargeFile;
    [ObservableProperty] private bool _hasMixedLineEndings;

    public bool WordWrap => AppHost.Settings.WordWrap;

    public EditorTabViewModel? ActiveEditor => ActiveGroup.Selected as EditorTabViewModel;

    public IEnumerable<TabViewModel> AllTabs => Groups.SelectMany(g => g.Tabs);

    public string RecentHint => Loc.T("Welcome.Recent");

    // =====================================================================================
    // Groups and selection

    public void OnGroupSelectionChanged(EditorGroupViewModel group)
    {
        if (group.Selected is not null) SetActiveGroup(group);
        else if (group == ActiveGroup) RefreshActive();
    }

    public void SetActiveGroup(EditorGroupViewModel group)
    {
        if (ActiveGroup != group)
        {
            ActiveGroup.IsActive = false;
            ActiveGroup = group;
            group.IsActive = true;
        }

        RefreshActive();
    }

    private void RefreshActive()
    {
        if (_statusTab is not null)
        {
            _statusTab.CaretMoved -= UpdateCaret;
            _statusTab.Document.PropertyChanged -= OnActiveDocumentChanged;
        }

        _statusTab = ActiveEditor;
        if (_statusTab is not null)
        {
            _statusTab.CaretMoved += UpdateCaret;
            _statusTab.Document.PropertyChanged += OnActiveDocumentChanged;
            if (_statusTab.Document.Path is { } path) Explorer.Reveal(path, expand: false);
        }

        UpdateStatus();
        UpdateTitle();
        Outline.SetTab(_statusTab);
    }

    private void OnActiveDocumentChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        UpdateStatus();
        if (e.PropertyName is nameof(DocumentModel.IsDirty) or nameof(DocumentModel.Path)) UpdateTitle();
    }

    public void UpdateTitle()
    {
        var parts = new List<string>();
        if (ActiveGroup.Selected is { } tab) parts.Add((tab.IsDirty ? "● " : "") + tab.Title);
        if (Explorer.RootName is { } root) parts.Add(root);
        parts.Add("CodeNova");
        WindowTitle = string.Join(" — ", parts);
    }

    public void UpdateStatus()
    {
        var tab = ActiveEditor;
        HasEditor = tab is not null;
        if (tab is null) return;
        var doc = tab.Document;
        EncodingText = doc.Encoding.Short;
        LineEndingText = LineEndings.Label(doc.LineEnding);
        HasMixedLineEndings = doc.MixedLineEndings;
        LanguageText = doc.Language.Name;
        IsLargeFile = doc.IsLarge;
        var s = AppHost.Settings;
        IndentText = s.InsertSpaces ? Loc.F("Status.Spaces", s.TabSize) : Loc.F("Status.TabSize", s.TabSize);
        UpdateCaret();
    }

    private void UpdateCaret()
    {
        var editor = ActiveEditor?.Editor?.Editor;
        if (editor is null)
        {
            CaretText = "";
            SelectionText = "";
            return;
        }

        var caret = editor.TextArea.Caret;
        CaretText = Loc.F("Status.Caret", caret.Line, caret.Column);
        var sel = editor.SelectionLength;
        SelectionText = sel > 0 ? Loc.F("Status.Selected", sel) : "";
    }

    // =====================================================================================
    // Opening files and folders

    /// <summary>Opens a file (or a folder as workspace). Returns the tab for files.</summary>
    /// <param name="forceGroup">Open in <paramref name="group"/> even when the file is already shown elsewhere (session restore of a split view).</param>
    public async Task<EditorTabViewModel?> OpenPathAsync(string path, EditorGroupViewModel? group = null, bool forceGroup = false)
    {
        if (Directory.Exists(path))
        {
            OpenFolder(path);
            return null;
        }

        if (!File.Exists(path))
        {
            await Dialogs.Info(Window!, Loc.T("Open.NotFoundTitle"), Loc.F("Open.NotFound", path));
            AppHost.Settings.RecentFiles.Remove(path);
            return null;
        }

        group ??= ActiveGroup;
        var existing = DocumentManager.Find(path);
        if (existing is not null)
        {
            var tab = group.FindEditor(existing) ?? (forceGroup ? null : AllTabs.OfType<EditorTabViewModel>().FirstOrDefault(t => t.Document == existing));
            if (tab is not null)
            {
                var g = Groups.First(x => x.Tabs.Contains(tab));
                g.Selected = tab;
                SetActiveGroup(g);
                tab.Focus();
                return tab;
            }

            // Open in another window: show the same document here as well.
            var shared = new EditorTabViewModel(existing);
            group.Add(shared);
            shared.Focus();
            return shared;
        }

        var size = new FileInfo(path).Length;
        if (size > TextFile.MaxBytes)
        {
            await Dialogs.Info(Window!, Loc.T("Open.TooLargeTitle"), Loc.F("Open.TooLarge", Path.GetFileName(path), TextFile.MaxBytes / 1024 / 1024));
            return null;
        }

        if (size > 200L * 1024 * 1024 &&
            !await Dialogs.Confirm(Window!, Loc.T("Open.HugeTitle"), Loc.F("Open.Huge", Path.GetFileName(path), size / 1024 / 1024), Loc.T("Open.Anyway"), "file-text"))
            return null;

        DocumentModel doc;
        try
        {
            doc = await DocumentModel.LoadAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Dialogs.Info(Window!, Loc.T("Open.ErrorTitle"), ex.Message);
            return null;
        }

        if (doc.LooksBinary &&
            !await Dialogs.Confirm(Window!, Loc.T("Open.BinaryTitle"), Loc.F("Open.Binary", Path.GetFileName(path)), Loc.T("Open.Anyway"), "file-text"))
        {
            doc.Release();
            return null;
        }

        // Replace an untouched empty untitled tab (like Notepad++).
        if (group.Selected is EditorTabViewModel { Document: { Path: null, IsDirty: false } d } empty && d.Document.TextLength == 0)
        {
            group.Remove(empty);
            empty.Close();
        }

        DocumentManager.Register(doc);
        var newTab = new EditorTabViewModel(doc);
        group.Add(newTab);
        SetActiveGroup(group);
        AppSettings.AddRecent(AppHost.Settings.RecentFiles, path);
        newTab.Focus();
        return newTab;
    }

    /// <summary>Opens a file and selects a range (search results).</summary>
    public async Task OpenAtAsync(string path, int offset, int length)
    {
        var tab = await OpenPathAsync(path);
        if (tab is null) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (tab.Editor is { } ed) EditorActions.SelectRange(ed.Editor, offset, length);
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    public void OpenFolder(string path)
    {
        Explorer.SetRoot(path);
        AppSettings.AddRecent(AppHost.Settings.RecentFolders, path);
        SidebarVisible = true;
        SidebarMode = "explorer";
        UpdateTitle();
    }

    [RelayCommand]
    private void NewFile()
    {
        var tab = new EditorTabViewModel(DocumentModel.CreateUntitled());
        ActiveGroup.Add(tab);
        tab.Focus();
    }

    [RelayCommand]
    private async Task OpenFile()
    {
        if (Window is null) return;
        var start = Explorer.RootPath is { } root ? await Window.StorageProvider.TryGetFolderFromPathAsync(root) : null;
        var files = await Window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("Menu.OpenFile"),
            AllowMultiple = true,
            SuggestedStartLocation = start
        });
        foreach (var file in files)
        {
            if (file.TryGetLocalPath() is { } path) await OpenPathAsync(path);
        }
    }

    [RelayCommand]
    private async Task OpenFolderPick()
    {
        if (Window is null) return;
        var picked = await Window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Loc.T("Menu.OpenFolder") });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is { } path) OpenFolder(path);
    }

    [RelayCommand]
    private void CloseFolder()
    {
        Explorer.SetRoot(null);
        UpdateTitle();
    }

    [RelayCommand]
    private async Task OpenRecent(string? path)
    {
        if (path is not null) await OpenPathAsync(path);
    }

    [RelayCommand]
    private void ClearRecent()
    {
        AppHost.Settings.RecentFiles.Clear();
        AppHost.Settings.RecentFolders.Clear();
        AppHost.Settings.Save();
    }

    // =====================================================================================
    // Saving and closing

    [RelayCommand]
    private async Task Save() => await SaveTabAsync(ActiveEditor);

    [RelayCommand]
    private async Task SaveAs() => await SaveTabAsync(ActiveEditor, saveAs: true);

    [RelayCommand]
    private async Task SaveAll()
    {
        foreach (var doc in AllTabs.OfType<EditorTabViewModel>().Select(t => t.Document).Distinct().Where(d => d.IsDirty).ToList())
        {
            var tab = AllTabs.OfType<EditorTabViewModel>().First(t => t.Document == doc);
            if (!await SaveTabAsync(tab)) return;
        }
    }

    public async Task<bool> SaveTabAsync(EditorTabViewModel? tab, bool saveAs = false)
    {
        if (tab is null || Window is null) return false;
        var doc = tab.Document;
        var path = doc.Path;
        if (saveAs || path is null)
        {
            var suggested = path is null ? null : await Window.StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(path)!);
            if (suggested is null && Explorer.RootPath is { } root) suggested = await Window.StorageProvider.TryGetFolderFromPathAsync(root);
            var file = await Window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Loc.T("Menu.SaveAs"),
                SuggestedFileName = path is null ? doc.Title + ".txt" : Path.GetFileName(path),
                SuggestedStartLocation = suggested,
                ShowOverwritePrompt = true
            });
            path = file?.TryGetLocalPath();
            if (path is null) return false;
        }

        var bad = TextEncodings.FirstUnrepresentable(doc.Document.Text, doc.Encoding);
        if (bad >= 0)
        {
            var ch = doc.Document.GetCharAt(bad);
            var loc = doc.Document.GetLocation(bad);
            var choice = await Dialogs.Choose(Window, Loc.T("Save.LossyTitle"), Loc.F("Save.Lossy", doc.Encoding.Short, ch, loc.Line, loc.Column), "triangle-alert",
                new DialogButton("cancel", Loc.T("Cancel"), "x"),
                new DialogButton("utf8", Loc.T("Save.AsUtf8"), "file-text"),
                new DialogButton("save", Loc.T("Save.Anyway"), "save", Primary: true));
            if (choice is null or "cancel") return false;
            if (choice == "utf8") doc.ChangeEncoding(TextEncodings.Utf8);
        }

        if (!saveAs && doc.ChangedOnDisk() &&
            !await Dialogs.Confirm(Window, Loc.T("Save.ConflictTitle"), Loc.F("Save.Conflict", doc.Title), Loc.T("Save.Overwrite"), "save"))
            return false;

        var oldPath = doc.Path;
        doc.IsBusy = true;
        try
        {
            doc.Save(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Dialogs.Info(Window, Loc.T("Save.ErrorTitle"), ex.Message);
            return false;
        }
        finally
        {
            doc.IsBusy = false;
        }

        if (oldPath != doc.Path) DocumentManager.Rename(doc, oldPath);
        AppSettings.AddRecent(AppHost.Settings.RecentFiles, path);
        Explorer.RefreshFor(path);
        UpdateTitle();
        return true;
    }

    [RelayCommand]
    private async Task CloseTab() => await CloseTabAsync(ActiveGroup.Selected);

    public async Task<bool> CloseTabAsync(TabViewModel? tab)
    {
        if (tab is null) return true;
        var group = Groups.FirstOrDefault(g => g.Tabs.Contains(tab));
        if (group is null) return true;
        if (tab is EditorTabViewModel { IsDirty: true } editor && editor.Document.Users <= 1)
        {
            group.Selected = tab;
            var choice = await Dialogs.Choose(Window!, Loc.T("Close.UnsavedTitle"), Loc.F("Close.Unsaved", editor.Title), "save",
                new DialogButton("cancel", Loc.T("Cancel"), "x"),
                new DialogButton("discard", Loc.T("Close.DontSave"), "trash-2"),
                new DialogButton("save", Loc.T("Save"), "save", Primary: true));
            if (choice is null or "cancel") return false;
            if (choice == "save" && !await SaveTabAsync(editor)) return false;
        }

        group.Remove(tab);
        tab.Close();
        if (group == Secondary && group.IsEmpty) CloseSplit();
        else if (group.IsEmpty) RefreshActive();
        return true;
    }

    [RelayCommand]
    private async Task CloseOthers(TabViewModel? keep)
    {
        keep ??= ActiveGroup.Selected;
        var group = Groups.FirstOrDefault(g => keep is not null && g.Tabs.Contains(keep)) ?? ActiveGroup;
        foreach (var t in group.Tabs.Where(t => t != keep).ToList())
        {
            if (!await CloseTabAsync(t)) return;
        }
    }

    [RelayCommand]
    private async Task CloseAll()
    {
        foreach (var t in AllTabs.ToList())
        {
            if (!await CloseTabAsync(t)) return;
        }
    }

    /// <summary>Hot exit applies when the session is saved anyway: last window or File → Exit.</summary>
    public static bool HotExitActive => AppHost.Settings is { HotExit: true, RestoreSession: true };

    /// <summary>Before the window closes: asks about unsaved documents that are shown only here (not with hot exit).</summary>
    public async Task<bool> ConfirmCloseAsync(bool hotExit = false)
    {
        if (hotExit && HotExitActive) return true;
        var mine = AllTabs.OfType<EditorTabViewModel>().Select(t => t.Document).Distinct()
            .Where(d => d.IsDirty && d.Users <= AllTabs.OfType<EditorTabViewModel>().Count(t => t.Document == d)).ToList();
        if (mine.Count == 0) return true;
        var names = string.Join("\n", mine.Take(8).Select(d => "• " + d.Title)) + (mine.Count > 8 ? "\n…" : "");
        var choice = await Dialogs.Choose(Window!, Loc.T("Close.UnsavedTitle"), Loc.F("Close.UnsavedMany", mine.Count, names), "save",
            new DialogButton("cancel", Loc.T("Cancel"), "x"),
            new DialogButton("discard", Loc.T("Close.DontSave"), "trash-2"),
            new DialogButton("save", Loc.T("Close.SaveAll"), "save-all", Primary: true));
        if (choice is null or "cancel") return false;
        if (choice == "save")
        {
            foreach (var doc in mine)
            {
                var tab = AllTabs.OfType<EditorTabViewModel>().First(t => t.Document == doc);
                if (!await SaveTabAsync(tab)) return false;
            }
        }

        return true;
    }

    /// <summary>Closes all tabs without asking (window is closing).</summary>
    public void DisposeTabs()
    {
        foreach (var group in Groups)
        {
            foreach (var tab in group.Tabs.ToList())
            {
                group.Remove(tab);
                tab.Close();
            }
        }

        Explorer.Dispose();
        Search.CancelSearch();
        Panel.Dispose();
        Tasks.StopAll();
        OutputLog.Revealed -= _revealChannel;
        LspManager.Notice -= _noticeHandler;
        DocumentModel.Saved -= _savedHandler;
        UpdateService.Changed -= _updateHandler;
        Loc.LanguageChanged -= OnUiLanguageChanged;
        Outline.Dispose();
    }

    [RelayCommand]
    private async Task ReloadFromDisk()
    {
        if (ActiveEditor?.Document is not { Path: not null } doc || Window is null) return;
        if (doc.IsDirty && !await Dialogs.Confirm(Window, Loc.T("Reload.Title"), Loc.F("Reload.Discard", doc.Title), Loc.T("Reload.Do"), "refresh-cw", danger: true))
            return;
        await ReloadSafeAsync(doc, null);
    }

    private async Task ReloadSafeAsync(DocumentModel doc, EncodingOption? encoding)
    {
        if (doc.IsBusy) return;
        doc.IsBusy = true;
        try
        {
            await doc.ReloadAsync(encoding);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Dialogs.Info(Window!, Loc.T("Open.ErrorTitle"), ex.Message);
        }
        finally
        {
            doc.IsBusy = false;
        }

        UpdateStatus();
    }

    private static bool _checkingExternal;

    /// <summary>
    /// Window activated: reload files changed by other programs. Unchanged documents reload silently; documents with
    /// unsaved edits are listed in one dialog (not one dialog per file). One check at a time across all windows.
    /// </summary>
    public async Task CheckExternalChangesAsync()
    {
        if (_checkingExternal || Window is null) return;
        Scm.Schedule();
        _checkingExternal = true;
        try
        {
            var changed = AllTabs.OfType<EditorTabViewModel>().Select(t => t.Document).Distinct()
                .Where(d => !d.IsBusy && d.ChangedOnDisk()).ToList();
            foreach (var doc in changed.Where(d => !d.IsDirty))
                await ReloadSafeAsync(doc, doc.Encoding.IsUnicode ? null : doc.Encoding);

            var conflicts = changed.Where(d => d.IsDirty).ToList();
            if (conflicts.Count == 0) return;
            var names = string.Join("\n", conflicts.Take(8).Select(d => "• " + d.Title)) + (conflicts.Count > 8 ? "\n…" : "");
            var message = conflicts.Count == 1 ? Loc.F("External.Changed", conflicts[0].Title) : Loc.F("External.ChangedMany", conflicts.Count, names);
            var choice = await Dialogs.Choose(Window, Loc.T("External.Title"), message, "refresh-cw",
                new DialogButton("keep", Loc.T(conflicts.Count == 1 ? "External.Keep" : "External.KeepAll"), "file-pen"),
                new DialogButton("reload", Loc.T(conflicts.Count == 1 ? "Reload.Do" : "External.ReloadAll"), "refresh-cw", Primary: true));
            foreach (var doc in conflicts)
            {
                if (choice == "reload") await ReloadSafeAsync(doc, null);
                else doc.AcknowledgeDiskChange();
            }
        }
        finally
        {
            _checkingExternal = false;
        }
    }

    // =====================================================================================
    // Encoding and line endings

    [RelayCommand]
    private async Task ReopenWithEncoding(EncodingOption? encoding)
    {
        if (encoding is null || ActiveEditor?.Document is not { Path: not null } doc || Window is null) return;
        if (doc.IsDirty && !await Dialogs.Confirm(Window, Loc.T("Reload.Title"), Loc.F("Reload.Discard", doc.Title), Loc.T("Reload.Do"), "refresh-cw", danger: true))
            return;
        await ReloadSafeAsync(doc, encoding);
    }

    [RelayCommand]
    private void SaveWithEncoding(EncodingOption? encoding)
    {
        if (encoding is null || ActiveEditor?.Document is not { } doc) return;
        doc.ChangeEncoding(encoding);
        UpdateStatus();
    }

    [RelayCommand]
    private void ConvertLineEndings(string? target)
    {
        if (ActiveEditor?.Document is not { } doc) return;
        doc.ConvertLineEndings(LineEndings.Parse(target, doc.LineEnding));
        UpdateStatus();
    }

    [RelayCommand]
    private void SetLanguage(LanguageInfo? language)
    {
        if (language is null || ActiveEditor?.Document is not { } doc) return;
        Languages.Remember(doc.Path, language);
        doc.Language = language;
        UpdateStatus();
    }

    // =====================================================================================
    // Edit

    private AvaloniaEdit.TextEditor? Ed => ActiveEditor?.Editor?.Editor;

    [RelayCommand] private void Undo() => Ed?.Undo();
    [RelayCommand] private void Redo() => Ed?.Redo();
    [RelayCommand] private void Cut() => Ed?.Cut();
    [RelayCommand] private void Copy() => Ed?.Copy();
    [RelayCommand] private void Paste() => Ed?.Paste();
    [RelayCommand] private void SelectAll() => Ed?.SelectAll();

    [RelayCommand]
    private void DuplicateLine()
    {
        if (Ed is { } e) EditorActions.DuplicateLines(e);
    }

    [RelayCommand]
    private void DeleteLine()
    {
        if (Ed is { } e) EditorActions.DeleteLines(e);
    }

    [RelayCommand]
    private void MoveLineUp()
    {
        if (Ed is { } e) EditorActions.MoveLines(e, true);
    }

    [RelayCommand]
    private void MoveLineDown()
    {
        if (Ed is { } e) EditorActions.MoveLines(e, false);
    }

    [RelayCommand]
    private void UpperCase()
    {
        if (Ed is { } e) EditorActions.ChangeCase(e, true);
    }

    [RelayCommand]
    private void LowerCase()
    {
        if (Ed is { } e) EditorActions.ChangeCase(e, false);
    }

    [RelayCommand]
    private void ToggleComment()
    {
        if (Ed is not { } e || ActiveEditor is not { } t) return;
        var lang = t.Document.Language;
        if (!string.IsNullOrEmpty(lang.Comment)) EditorActions.ToggleComment(e, lang.Comment);
        else if (lang.BlockOpen is { } open && lang.BlockClose is { } close) EditorActions.ToggleBlockComment(e, open, close);
    }

    [RelayCommand]
    private void TrimWhitespace()
    {
        if (Ed is { } e) EditorActions.TrimTrailingWhitespace(e.Document);
    }

    // =====================================================================================
    // Search

    [RelayCommand]
    private void Find() => OpenSearchPanel(false);

    [RelayCommand]
    private void Replace() => OpenSearchPanel(true);

    private void OpenSearchPanel(bool replace)
    {
        if (Ed is not { } e) return;
        var panel = e.SearchPanel;
        if (panel is null) return;
        if (!e.TextArea.Selection.IsEmpty && !e.TextArea.Selection.IsMultiline) panel.SearchPattern = e.SelectedText;
        panel.IsReplaceMode = replace;
        panel.Open();
        panel.Reactivate();
    }

    [RelayCommand]
    private void FindNext() => Ed?.SearchPanel?.FindNext();

    [RelayCommand]
    private void FindPrevious() => Ed?.SearchPanel?.FindPrevious();

    [RelayCommand]
    private void FindInFiles()
    {
        Panel.Tab = "search";
        BottomPanelVisible = true;
        if (Ed is { } e && !e.TextArea.Selection.IsEmpty && !e.TextArea.Selection.IsMultiline) Search.Query = e.SelectedText;
        Search.RequestFocus();
    }

    [RelayCommand]
    private async Task GoToLine()
    {
        if (Ed is not { } e || Window is null) return;
        var input = await Dialogs.Input(Window, Loc.T("GoTo.Title"), Loc.F("GoTo.Label", e.Document.LineCount), e.TextArea.Caret.Line.ToString(), Loc.T("GoTo.Go"), "corner-down-left");
        if (input is null) return;
        var parts = input.Split([':', ','], StringSplitOptions.TrimEntries);
        if (int.TryParse(parts[0], out var line))
        {
            var col = parts.Length > 1 && int.TryParse(parts[1], out var c) ? c : 1;
            EditorActions.GoToLine(e, line, col);
        }
    }

    // =====================================================================================
    // View

    [RelayCommand]
    private void ToggleSidebar()
    {
        SidebarVisible = !SidebarVisible;
        AppHost.Settings.SidebarVisible = SidebarVisible;
    }

    [RelayCommand]
    private void ShowSidebar(string? mode)
    {
        mode ??= "explorer";
        if (SidebarVisible && SidebarMode == mode)
        {
            SidebarVisible = false;
        }
        else
        {
            SidebarMode = mode;
            SidebarVisible = true;
        }

        AppHost.Settings.SidebarVisible = SidebarVisible;
    }

    [RelayCommand]
    private void ToggleBottomPanel() => BottomPanelVisible = !BottomPanelVisible;

    /// <summary>Shows a tab of the bottom panel (search, problems, output, terminal); again on the visible tab hides the panel.</summary>
    [RelayCommand]
    private void ShowPanel(string? tab)
    {
        tab ??= "search";
        if (BottomPanelVisible && Panel.Tab == tab)
        {
            BottomPanelVisible = false;
            ActiveEditor?.Focus();
            return;
        }

        if (tab == "terminal")
        {
            Panel.ShowTerminal();
            return;
        }

        if (tab == "search")
        {
            FindInFiles();
            return;
        }

        Panel.Tab = tab;
        if (tab == "problems") Panel.RefreshProblems();
        BottomPanelVisible = true;
    }

    /// <summary>Magnifier in the activity bar: shows the search panel (focus in the search box) or hides it.</summary>
    [RelayCommand]
    private void ToggleSearch()
    {
        if (BottomPanelVisible && Panel.IsSearch)
        {
            BottomPanelVisible = false;
            ActiveEditor?.Focus();
            return;
        }

        FindInFiles();
    }

    [RelayCommand]
    private void ToggleWordWrap()
    {
        AppHost.Settings.WordWrap = !AppHost.Settings.WordWrap;
        AppHost.NotifyEditorSettingsChanged();
        OnPropertyChanged(nameof(WordWrap));
    }

    [RelayCommand]
    private void ToggleWhitespace()
    {
        AppHost.Settings.ShowWhitespace = !AppHost.Settings.ShowWhitespace;
        AppHost.NotifyEditorSettingsChanged();
    }

    [RelayCommand]
    private void ToggleEndOfLine()
    {
        AppHost.Settings.ShowEndOfLine = !AppHost.Settings.ShowEndOfLine;
        AppHost.NotifyEditorSettingsChanged();
    }

    [RelayCommand]
    private void ToggleLineNumbers()
    {
        AppHost.Settings.ShowLineNumbers = !AppHost.Settings.ShowLineNumbers;
        AppHost.NotifyEditorSettingsChanged();
    }

    [RelayCommand] private void ZoomIn() => CodeEditor.Zoom(1);
    [RelayCommand] private void ZoomOut() => CodeEditor.Zoom(-1);
    [RelayCommand] private void ZoomReset() => CodeEditor.Zoom(0);

    [RelayCommand]
    private void SetIndentation(string? value)
    {
        // "s4" = 4 spaces, "t4" = tabs with width 4
        if (value is not { Length: >= 2 } || !int.TryParse(value[1..], out var size)) return;
        AppHost.Settings.InsertSpaces = value[0] == 's';
        AppHost.Settings.TabSize = size;
        AppHost.NotifyEditorSettingsChanged();
        UpdateStatus();
    }

    // =====================================================================================
    // Split view and windows

    [RelayCommand]
    private void SplitRight() => Split(false);

    [RelayCommand]
    private void SplitBelow() => Split(true);

    private void Split(bool down)
    {
        SplitDown = down;
        if (Secondary is null)
        {
            Secondary = new EditorGroupViewModel(this);
            Groups.Add(Secondary);
        }

        var target = ActiveGroup == Primary ? Secondary : Primary;
        if (ActiveEditor is { } editor)
        {
            var existing = target.FindEditor(editor.Document);
            if (existing is null)
            {
                existing = new EditorTabViewModel(editor.Document);
                target.Add(existing);
            }
            else
            {
                target.Selected = existing;
            }

            SetActiveGroup(target);
            existing.Focus();
        }
    }

    [RelayCommand]
    public void CloseSplit()
    {
        if (Secondary is not { } second) return;
        foreach (var tab in second.Tabs.ToList())
        {
            second.Remove(tab);
            if (tab is EditorTabViewModel e && Primary.FindEditor(e.Document) is not null)
            {
                tab.Close(); // already shown on the left
                continue;
            }

            tab.DetachView();
            Primary.Add(tab, select: false);
        }

        Groups.Remove(second);
        Secondary = null;
        SetActiveGroup(Primary);
    }

    /// <summary>Moves a tab to another group of this window (drag and drop).</summary>
    public void MoveTab(TabViewModel tab, EditorGroupViewModel target, int index)
    {
        var source = Groups.FirstOrDefault(g => g.Tabs.Contains(tab));
        if (source is null) return;
        if (source == target)
        {
            target.Move(tab, index);
            return;
        }

        if (tab is EditorTabViewModel e && target.FindEditor(e.Document) is { } dup)
        {
            source.Remove(tab);
            tab.Close();
            target.Selected = dup;
        }
        else
        {
            source.Remove(tab);
            tab.DetachView();
            target.Add(tab, true, index);
        }

        if (source == Secondary && source.IsEmpty) CloseSplit();
        SetActiveGroup(target);
    }

    /// <summary>Removes a tab from this window so it can move to another one.</summary>
    public void TakeOut(TabViewModel tab)
    {
        var source = Groups.FirstOrDefault(g => g.Tabs.Contains(tab));
        if (source is null) return;
        source.Remove(tab);
        tab.DetachView();
        if (source == Secondary && source.IsEmpty) CloseSplit();
        else if (source.IsEmpty) RefreshActive();
    }

    [RelayCommand]
    private void MoveTabToNewWindow(TabViewModel? tab)
    {
        tab ??= ActiveGroup.Selected;
        if (tab is null) return;
        TakeOut(tab);
        AppHost.Windows.OpenWithTab(tab, null);
    }

    // =====================================================================================
    // Live preview

    /// <summary>Opens the live preview of the active HTML file (or the folder) next to the editor.</summary>
    [RelayCommand]
    private void OpenPreview()
    {
        var file = ActiveEditor?.Document.Path;
        if (file is null && Explorer.RootPath is null)
        {
            _ = Dialogs.Info(Window!, Loc.T("Preview.NothingTitle"), Loc.T("Preview.Nothing"));
            return;
        }

        var root = LivePreview.RootFor(file, Explorer.RootPath);
        var host = LivePreview.ExternalHostFor(root);
        var server = host is null ? LivePreview.ServerFor(root) : null;
        var url = host is not null ? LivePreview.ExternalUrlFor(host, root, file) : LivePreview.UrlFor(server!, file);

        // Already open for this folder: show it and go to the page.
        if (AllTabs.OfType<PreviewTabViewModel>().FirstOrDefault(p => string.Equals(p.Root, root, StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            var g = Groups.First(x => x.Tabs.Contains(existing));
            g.Selected = existing;
            if (file is not null) existing.ShowFile(file);
            return;
        }

        var editorGroup = ActiveGroup;
        if (Secondary is null)
        {
            SplitDown = false;
            Secondary = new EditorGroupViewModel(this);
            Groups.Add(Secondary);
        }

        var target = editorGroup == Primary ? Secondary : Primary;
        target.Add(new PreviewTabViewModel(server, root, url, host));
        // Keep typing in the editor.
        SetActiveGroup(editorGroup);
        ActiveEditor?.Focus();
    }

    /// <summary>The same live page in the default browser (live reload works there as well).</summary>
    [RelayCommand]
    private void OpenPreviewInBrowser()
    {
        var file = ActiveEditor?.Document.Path;
        if (file is null && Explorer.RootPath is null) return;
        var root = LivePreview.RootFor(file, Explorer.RootPath);
        if (LivePreview.ExternalHostFor(root) is { } host)
        {
            Shell.OpenWebUrl(LivePreview.ExternalUrlFor(host, root, file).ToString());
            return;
        }

        var server = LivePreview.ServerFor(root);
        Shell.OpenWebUrl(LivePreview.UrlFor(server, file).ToString());
    }

    [RelayCommand]
    private void NextTab() => CycleTab(1);

    [RelayCommand]
    private void PreviousTab() => CycleTab(-1);

    private void CycleTab(int dir)
    {
        var g = ActiveGroup;
        if (g.Tabs.Count < 2 || g.Selected is null) return;
        var i = (g.Tabs.IndexOf(g.Selected) + dir + g.Tabs.Count) % g.Tabs.Count;
        g.Selected = g.Tabs[i];
        if (g.Selected is EditorTabViewModel e) e.Focus();
    }

    [RelayCommand]
    private void FocusOtherGroup()
    {
        if (Secondary is null) return;
        SetActiveGroup(ActiveGroup == Primary ? Secondary : Primary);
        if (ActiveEditor is { } e) e.Focus();
    }

    [RelayCommand]
    private void NewWindow() => AppHost.Windows.OpenEmpty();

    [RelayCommand]
    private void Exit() => AppHost.Windows.ExitAll();

    [RelayCommand]
    private void OpenSettings()
    {
        var existing = AllTabs.OfType<SettingsTabViewModel>().FirstOrDefault();
        if (existing is not null)
        {
            var g = Groups.First(x => x.Tabs.Contains(existing));
            g.Selected = existing;
            SetActiveGroup(g);
            return;
        }

        ActiveGroup.Add(new SettingsTabViewModel());
    }

    [RelayCommand]
    private void OpenAbout()
    {
        var existing = AllTabs.OfType<AboutTabViewModel>().FirstOrDefault();
        if (existing is not null)
        {
            var g = Groups.First(x => x.Tabs.Contains(existing));
            g.Selected = existing;
            SetActiveGroup(g);
            return;
        }

        ActiveGroup.Add(new AboutTabViewModel());
    }

    [RelayCommand]
    private void OpenRepository() => Shell.OpenWebUrl(AppHost.RepositoryUrl);

    [RelayCommand]
    private void OpenReleases() => Shell.OpenWebUrl(AppHost.RepositoryUrl + "/releases");

    /// <summary>Help › Open logs folder: crash logs for bug reports (created on demand).</summary>
    [RelayCommand]
    private void OpenLogsFolder()
    {
        try
        {
            Directory.CreateDirectory(CrashLog.Folder);
            Shell.Open(CrashLog.Folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowNotice(ex.Message);
        }
    }

    /// <summary>Help › Copy diagnostic info: version, OS, runtime, key settings and language servers – for bug reports.</summary>
    [RelayCommand]
    private async Task CopyDiagnostics()
    {
        if (Window?.Clipboard is not { } clipboard) return;
        var s = AppHost.Settings;
        var crashes = Directory.Exists(CrashLog.Folder) ? Directory.GetFiles(CrashLog.Folder, "crash-*.txt").Length : 0;
        var servers = string.Join(", ", LspManager.Statuses.Where(x => x.State is not "idle" and not "off").Select(x => $"{x.Name}={x.State}"));
        var text = string.Join(Environment.NewLine,
            $"CodeNova {AppHost.Version}{(AppPaths.IsPortable ? " (portable)" : "")}",
            $"OS: {System.Runtime.InteropServices.RuntimeInformation.OSDescription} {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}",
            $".NET: {Environment.Version}",
            $"Theme: {s.Theme}, language: {s.Language}, animations: {s.Animations}",
            $"LSP: {s.LspEnabled}, Git: {s.Git}, hot exit: {s.HotExit}",
            $"Open tabs: {AllTabs.Count()}, windows: {AppHost.Windows.All.Count}",
            $"Language servers: {(servers.Length == 0 ? "-" : servers)}",
            $"Crash logs: {crashes}");
        await clipboard.SetTextAsync(text);
        ShowNotice(Loc.T("Diag.Copied"));
    }

    [RelayCommand]
    private void RevealActive()
    {
        if (ActiveEditor?.Document.Path is { } p) Shell.Reveal(p);
    }

    [RelayCommand]
    private async Task CopyPath()
    {
        if (ActiveEditor?.Document.Path is { } p && Window?.Clipboard is { } clipboard) await clipboard.SetTextAsync(p);
    }

    // =====================================================================================
    // Session

    public WindowSession GetSession(bool withBackups = false)
    {
        var backups = withBackups && HotExitActive ? WriteBackups() : [];
        static IEnumerable<string> Paths(EditorGroupViewModel? g) =>
            g?.Tabs.OfType<EditorTabViewModel>().Select(t => t.Document.Path).OfType<string>() ?? [];
        return new WindowSession
        {
            Folder = Explorer.RootPath,
            Files = Paths(Primary).ToList(),
            SecondGroup = Paths(Secondary).ToList(),
            SplitDown = SplitDown,
            Active = ActiveEditor?.Document.Path,
            Previews = Groups.SelectMany((g, gi) => g.Tabs.OfType<PreviewTabViewModel>().Select(p => new PreviewSession
            {
                Root = p.Root,
                Url = p.CurrentUrl.ToString(),
                Group = gi,
                Width = p.DeviceWidth
            })).ToList(),
            Backups = backups
        };
    }

    private static string BackupDirectory
    {
        get
        {
            var dir = Path.Combine(AppPaths.DataDirectory, "backups");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>Hot exit: the text of every unsaved document goes into the backups folder.</summary>
    private List<DocumentBackup> WriteBackups()
    {
        var list = new List<DocumentBackup>();
        var done = new HashSet<DocumentModel>();
        for (var gi = 0; gi < Groups.Count; gi++)
        {
            foreach (var tab in Groups[gi].Tabs.OfType<EditorTabViewModel>())
            {
                var doc = tab.Document;
                if (!doc.IsDirty || !done.Add(doc)) continue;
                if (doc.Path is null && doc.Document.TextLength == 0) continue;
                try
                {
                    var file = Guid.NewGuid().ToString("N") + ".txt";
                    File.WriteAllText(Path.Combine(BackupDirectory, file), doc.Document.Text, new System.Text.UTF8Encoding(false));
                    list.Add(new DocumentBackup { Path = doc.Path, File = file, Group = gi, Encoding = doc.Encoding.Id });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A backup that cannot be written is lost – the next start simply shows the file from disk.
                }
            }
        }

        return list;
    }

    /// <summary>Puts the unsaved texts of the last session back (documents stay unsaved until you save them).</summary>
    private async Task RestoreBackupsAsync(IEnumerable<DocumentBackup> backups, string? folder = null, string notice = "HotExit.Restored")
    {
        var restored = 0;
        folder ??= BackupDirectory;
        foreach (var b in backups)
        {
            var file = Path.Combine(folder, b.File);
            if (!File.Exists(file)) continue;
            string text;
            try
            {
                text = await File.ReadAllTextAsync(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var group = b.Group > 0 && Secondary is not null ? Secondary : Primary;
            EditorTabViewModel? tab = null;
            if (b.Path is not null && File.Exists(b.Path)) tab = await OpenPathAsync(b.Path, group, forceGroup: true);
            if (tab is null)
            {
                // Untitled (or the file is gone): a new untitled tab with the text.
                tab = new EditorTabViewModel(DocumentModel.CreateUntitled());
                group.Add(tab);
            }

            var doc = tab.Document;
            if (b.Encoding is { } enc && TextEncodings.ById(enc) is { } e && e.Id != doc.Encoding.Id) doc.ChangeEncoding(e);
            if (doc.Document.Text != text) doc.Document.Replace(0, doc.Document.TextLength, text);
            doc.Touch();
            restored++;
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        if (restored > 0) ShowNotice(Loc.F(notice, restored));
    }

    /// <summary>After a crash: unsaved texts from the recovery folder come back as unsaved documents.</summary>
    public Task RestoreRecoveryAsync(IEnumerable<DocumentBackup> backups) => RestoreBackupsAsync(backups, Recovery.FolderPath, "Recovery.Restored");

    public async Task RestoreAsync(WindowSession session)
    {
        if (session.Folder is { } folder && Directory.Exists(folder)) OpenFolder(folder);
        foreach (var f in session.Files.Where(File.Exists)) await OpenPathAsync(f, Primary);
        if (session.SecondGroup.Count > 0)
        {
            SplitDown = session.SplitDown;
            Secondary = new EditorGroupViewModel(this);
            Groups.Add(Secondary);
            foreach (var f in session.SecondGroup.Where(File.Exists)) await OpenPathAsync(f, Secondary, forceGroup: true);
            if (Secondary.IsEmpty) CloseSplit();
        }

        foreach (var pv in session.Previews.Where(p => Directory.Exists(p.Root)))
        {
            var host = LivePreview.ExternalHostFor(pv.Root);
            var server = host is null ? LivePreview.ServerFor(pv.Root) : null;
            var start = host ?? server!.BaseUri;
            // Same server port is not guaranteed: keep only the path of the saved URL.
            if (Uri.TryCreate(pv.Url, UriKind.Absolute, out var saved) && server is not null) start = new Uri(server.BaseUri, saved.PathAndQuery);
            else if (saved is not null && host is not null && saved.AbsoluteUri.StartsWith(host.AbsoluteUri, StringComparison.OrdinalIgnoreCase)) start = saved;
            EditorGroupViewModel group = Primary;
            if (pv.Group > 0)
            {
                if (Secondary is null)
                {
                    Secondary = new EditorGroupViewModel(this);
                    Groups.Add(Secondary);
                }

                group = Secondary;
            }

            var editorSelected = group.Selected;
            group.Add(new PreviewTabViewModel(server, pv.Root, start, host) { DeviceWidth = pv.Width });
            if (editorSelected is not null) group.Selected = editorSelected;
        }

        await RestoreBackupsAsync(session.Backups);

        if (session.Active is { } active && DocumentManager.Find(active) is { } doc)
        {
            foreach (var g in Groups)
            {
                if (g.FindEditor(doc) is { } t)
                {
                    g.Selected = t;
                    SetActiveGroup(g);
                    break;
                }
            }
        }
    }
}
