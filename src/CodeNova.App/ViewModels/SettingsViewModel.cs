using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CodeNova.App.Controls;
using CodeNova.App.Localization;
using CodeNova.App.Services;
using CodeNova.App.Views;
using CodeNova.Core.Settings;
using CodeNova.Core.Text;
using CodeNova.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CodeNova.App.ViewModels;

public sealed record Choice(string Value, string Name)
{
    public override string ToString() => Name;
}

/// <summary>One file type group on the settings page.</summary>
public sealed partial class FileTypeItem(CodeNova.Core.Files.FileTypeGroup group, bool registered) : ObservableObject
{
    public CodeNova.Core.Files.FileTypeGroup Group { get; } = group;
    public string Name => Loc.T("FileTypes." + Group.Id);
    public string Icon => Group.Icon;
    public string Extensions => string.Join("  ", Group.Extensions);

    [ObservableProperty]
    private bool _isChecked = registered;

    [ObservableProperty]
    private bool _isRegistered = registered;

    public void RaiseName() => OnPropertyChanged(nameof(Name));
}

public sealed partial class AccentSwatch(string hex, bool selected) : ObservableObject
{
    public string Hex { get; } = hex;
    public IBrush Brush { get; } = new SolidColorBrush(Color.Parse(hex));

    [ObservableProperty]
    private bool _isSelected = selected;
}

/// <summary>Settings page. Every change is applied right away and saved.</summary>
public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    private readonly AppSettings _s = AppHost.Settings;

    public SettingsViewModel()
    {
        Languages = [.. Loc.Languages.Select(l => new Choice(l.Code, l.Name))];
        _themes = BuildThemes();
        // The language subscription lives in SettingsTabViewModel (it ends with the tab; a lambda here leaked every page).
        Encodings = [.. TextEncodings.All.Select(e => new Choice(e.Id, e.Name))];
        LineEndingChoices = [new("CRLF", "Windows (CRLF)"), new("LF", "Unix (LF)"), new("CR", "Classic Mac (CR)")];
        Accents = [.. ThemeService.AccentPresets.Select(h => new AccentSwatch(h, string.Equals(h, _s.Accent, StringComparison.OrdinalIgnoreCase)))];
        _accentTimer.Tick += (_, _) =>
        {
            _accentTimer.Stop();
            AppHost.Theme.Apply();
            Save();
        };
        _isShellRegistered = ShellIntegration.IsRegistered();
        FileTypes = [.. CodeNova.Core.Files.FileTypeGroups.All.Select(g => new FileTypeItem(g, FileTypeRegistration.IsRegistered(g.ProgId)))];
    }

    public IReadOnlyList<Choice> Languages { get; }

    /// <summary>UI language changed: rebuild translated choice lists.</summary>
    public void RefreshLanguage()
    {
        Themes = BuildThemes();
        OnPropertyChanged(nameof(Theme));
        OnPropertyChanged(nameof(ShellChoices));
        foreach (var f in FileTypes) f.RaiseName();
    }
    private static IReadOnlyList<Choice> BuildThemes() =>
        [new("Dark", Loc.T("Settings.ThemeDark")), new("Mica", Loc.T("Settings.ThemeMica")), new("Light", Loc.T("Settings.ThemeLight")), new("System", Loc.T("Settings.ThemeSystem"))];

    [ObservableProperty]
    private IReadOnlyList<Choice> _themes;
    public IReadOnlyList<Choice> Encodings { get; }
    public IReadOnlyList<Choice> LineEndingChoices { get; }
    public ObservableCollection<AccentSwatch> Accents { get; }

    public bool ShellSupported => ShellIntegration.IsSupported;
    public bool IsPortable => AppPaths.IsPortable;
    public string DataFolder => AppPaths.DataDirectory;

    private void Save() => _s.Save();

    public void Dispose()
    {
    }

    // ---- Quick settings / display

    public bool ShowHints
    {
        get => _s.ShowHints;
        set
        {
            _s.ShowHints = value;
            Save();
            HintText.RaiseVisibilityChanged();
            OnPropertyChanged();
        }
    }

    public bool OverviewRuler { get => _s.OverviewRuler; set { _s.OverviewRuler = value; Editor(); OnPropertyChanged(); } }
    public bool Breadcrumbs { get => _s.Breadcrumbs; set { _s.Breadcrumbs = value; Editor(); OnPropertyChanged(); } }
    public bool GitGutter { get => _s.GitGutter; set { _s.GitGutter = value; Editor(); OnPropertyChanged(); } }

    public bool Git
    {
        get => _s.Git;
        set
        {
            _s.Git = value;
            Editor();
            foreach (var w in Windows) _ = w.Scm.RefreshAsync();
            OnPropertyChanged();
        }
    }

    public bool GitAvailable => Core.Git.GitRepo.IsAvailable;

    public bool PreviewClickToSource
    {
        get => _s.PreviewClickToSource;
        set
        {
            _s.PreviewClickToSource = value;
            Save();
            LivePreview.ApplySettings();
            OnPropertyChanged();
        }
    }

    private static IEnumerable<MainWindowViewModel> Windows => AppHost.Windows.All.Select(w => w.ViewModel);

    private void Editor()
    {
        AppHost.NotifyEditorSettingsChanged();
        foreach (var w in Windows) w.UpdateStatus();
    }

    // ---- Appearance

    public Choice Language
    {
        get => Languages.FirstOrDefault(l => l.Value == _s.Language) ?? Languages[0];
        set
        {
            if (value is null || value.Value == _s.Language) return;
            _s.Language = value.Value;
            Loc.Apply(value.Value);
            Save();
            OnPropertyChanged();
        }
    }

    public Choice Theme
    {
        get => Themes.FirstOrDefault(t => t.Value == _s.Theme) ?? Themes[0];
        set
        {
            if (value is null || value.Value == _s.Theme) return;
            _s.Theme = value.Value;
            AppHost.Theme.Apply();
            Save();
            OnPropertyChanged();
        }
    }

    // Dragging in the color picker changes the color many times a second: re-theme only after a short pause.
    private readonly Avalonia.Threading.DispatcherTimer _accentTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };

    /// <summary>Accent color (Avalonia color picker); alpha is ignored.</summary>
    public Color AccentColor
    {
        get => ThemeService.ParseOr(_s.Accent, Color.Parse(AppSettings.DefaultAccent));
        set
        {
            var hex = $"#{value.R:X2}{value.G:X2}{value.B:X2}";
            if (string.Equals(hex, _s.Accent, StringComparison.OrdinalIgnoreCase)) return;
            _s.Accent = hex;
            foreach (var a in Accents) a.IsSelected = string.Equals(a.Hex, hex, StringComparison.OrdinalIgnoreCase);
            OnPropertyChanged();
            OnPropertyChanged(nameof(AccentHex));
            _accentTimer.Stop();
            _accentTimer.Start();
        }
    }

    public string AccentHex => _s.Accent.ToUpperInvariant();

    /// <summary>Windows accent color instead of the own one (presets and picker are disabled meanwhile).</summary>
    public bool SystemAccent
    {
        get => _s.SystemAccent;
        set
        {
            _s.SystemAccent = value;
            Save();
            AppHost.Theme.Apply();
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void PickAccent(AccentSwatch? swatch)
    {
        if (swatch is not null) AccentColor = Color.Parse(swatch.Hex);
    }

    // ---- Editor

    public string EditorFont
    {
        get => _s.EditorFont;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || value == _s.EditorFont) return;
            _s.EditorFont = value;
            Editor();
        }
    }

    public decimal FontSize
    {
        get => (decimal)_s.FontSize;
        set
        {
            _s.FontSize = Math.Clamp((double)value, 6, 48);
            Editor();
            OnPropertyChanged();
        }
    }

    public decimal TabSize
    {
        get => _s.TabSize;
        set
        {
            _s.TabSize = (int)Math.Clamp(value, 1, 16);
            Editor();
            OnPropertyChanged();
        }
    }

    public bool InsertSpaces { get => _s.InsertSpaces; set { _s.InsertSpaces = value; Editor(); OnPropertyChanged(); } }
    public bool WordWrap { get => _s.WordWrap; set { _s.WordWrap = value; Editor(); OnPropertyChanged(); } }
    public bool ShowLineNumbers { get => _s.ShowLineNumbers; set { _s.ShowLineNumbers = value; Editor(); OnPropertyChanged(); } }
    public bool HighlightCurrentLine { get => _s.HighlightCurrentLine; set { _s.HighlightCurrentLine = value; Editor(); OnPropertyChanged(); } }
    public bool ShowWhitespace { get => _s.ShowWhitespace; set { _s.ShowWhitespace = value; Editor(); OnPropertyChanged(); } }
    public bool ShowEndOfLine { get => _s.ShowEndOfLine; set { _s.ShowEndOfLine = value; Editor(); OnPropertyChanged(); } }
    public bool ShowColorSwatches { get => _s.ShowColorSwatches; set { _s.ShowColorSwatches = value; Editor(); OnPropertyChanged(); } }
    public bool BracketHighlight { get => _s.BracketHighlight; set { _s.BracketHighlight = value; Editor(); OnPropertyChanged(); } }

    // ---- Files

    public Choice DefaultEncoding
    {
        get => Encodings.FirstOrDefault(e => e.Value == _s.DefaultEncoding) ?? Encodings[0];
        set
        {
            if (value is null) return;
            _s.DefaultEncoding = value.Value;
            Save();
            OnPropertyChanged();
        }
    }

    public Choice DefaultLineEnding
    {
        get => LineEndingChoices.FirstOrDefault(e => e.Value == _s.DefaultLineEnding) ?? LineEndingChoices[0];
        set
        {
            if (value is null) return;
            _s.DefaultLineEnding = value.Value;
            Save();
            OnPropertyChanged();
        }
    }

    public decimal LargeFileMb
    {
        get => _s.LargeFileMb;
        set
        {
            _s.LargeFileMb = (int)Math.Clamp(value, 1, 700);
            Save();
            OnPropertyChanged();
        }
    }

    public bool TrimOnSave { get => _s.TrimTrailingWhitespaceOnSave; set { _s.TrimTrailingWhitespaceOnSave = value; Save(); OnPropertyChanged(); } }
    public bool RestoreSession { get => _s.RestoreSession; set { _s.RestoreSession = value; Save(); OnPropertyChanged(); } }
    public bool HotExit { get => _s.HotExit; set { _s.HotExit = value; Save(); OnPropertyChanged(); } }
    public bool Folding { get => _s.Folding; set { _s.Folding = value; Editor(); OnPropertyChanged(); } }
    public bool SingleInstance { get => _s.SingleInstance; set { _s.SingleInstance = value; Save(); OnPropertyChanged(); } }

    // ---- Live preview

    public bool PreviewWhileTyping { get => _s.PreviewWhileTyping; set { _s.PreviewWhileTyping = value; Save(); OnPropertyChanged(); } }

    public decimal PreviewDelayMs
    {
        get => _s.PreviewDelayMs;
        set
        {
            _s.PreviewDelayMs = (int)Math.Clamp(value, 50, 5000);
            Save();
            OnPropertyChanged();
        }
    }

    // ---- Explorer and search

    public string ExplorerHidden
    {
        get => string.Join(", ", _s.ExplorerHidden);
        set
        {
            _s.ExplorerHidden = Split(value);
            Save();
            foreach (var w in Windows) w.Explorer.RefreshCommand.Execute(null);
        }
    }

    public string SearchSkipFolders
    {
        get => string.Join(", ", _s.SearchSkipFolders);
        set
        {
            _s.SearchSkipFolders = Split(value);
            Save();
        }
    }

    public decimal SearchMaxFileMb
    {
        get => _s.SearchMaxFileMb;
        set
        {
            _s.SearchMaxFileMb = (int)Math.Clamp(value, 1, 500);
            Save();
            OnPropertyChanged();
        }
    }

    public bool HideUnityMeta
    {
        get => _s.HideUnityMeta;
        set
        {
            _s.HideUnityMeta = value;
            Save();
            foreach (var w in Windows) w.Explorer.RefreshCommand.Execute(null);
            OnPropertyChanged();
        }
    }

    public bool Animations { get => _s.Animations; set { _s.Animations = value; Save(); OnPropertyChanged(); } }

    /// <summary>Windows 11 only (Mica); Windows 10 keeps the solid colors.</summary>
    public bool TransparencySupported => Backdrop.MicaSupported;

    public bool Transparency
    {
        get => _s.Transparency;
        set
        {
            _s.Transparency = value;
            Save();
            Backdrop.ApplyAll(AppHost.Theme);
            OnPropertyChanged();
        }
    }

    // ---- Activity bar buttons

    public bool ActivityExplorer { get => _s.ActivityExplorer; set { _s.ActivityExplorer = value; Activity(); } }
    public bool ActivityOutline { get => _s.ActivityOutline; set { _s.ActivityOutline = value; Activity(); } }
    public bool ActivitySearch { get => _s.ActivitySearch; set { _s.ActivitySearch = value; Activity(); } }
    public bool ActivityTerminal { get => _s.ActivityTerminal; set { _s.ActivityTerminal = value; Activity(); } }
    public bool ActivityScm { get => _s.ActivityScm; set { _s.ActivityScm = value; Activity(); } }
    public bool ActivityExtensions { get => _s.ActivityExtensions; set { _s.ActivityExtensions = value; Activity(); } }

    private void Activity([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        Save();
        foreach (var w in Windows) w.RefreshActivityBar();
        OnPropertyChanged(name);
    }

    // ---- Completion and language servers

    public bool AutoCompletion { get => _s.AutoCompletion; set { _s.AutoCompletion = value; Save(); OnPropertyChanged(); } }
    public bool WordCompletion { get => _s.WordCompletion; set { _s.WordCompletion = value; Save(); OnPropertyChanged(); } }
    public bool Emmet { get => _s.Emmet; set { _s.Emmet = value; Save(); OnPropertyChanged(); } }
    public bool AutoClosePairs { get => _s.AutoClosePairs; set { _s.AutoClosePairs = value; Save(); OnPropertyChanged(); } }

    public bool LspEnabled
    {
        get => _s.LspEnabled;
        set
        {
            _s.LspEnabled = value;
            Save();
            LspManager.RestartAll();
            OnPropertyChanged();
        }
    }

    public bool ShowDiagnostics
    {
        get => _s.ShowDiagnostics;
        set
        {
            _s.ShowDiagnostics = value;
            Save();
            LspManager.RestartAll();
            OnPropertyChanged();
        }
    }

    public ObservableCollection<ServerStatus> Servers => LspManager.Statuses;

    [RelayCommand]
    private void RestartServers() => LspManager.RestartAll();

    [RelayCommand]
    private async Task CopyInstall(ServerStatus? server)
    {
        if (server is null || AppHost.Windows.Active?.Clipboard is not { } cb) return;
        await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(cb, server.InstallHint);
    }

    [RelayCommand]
    private void OpenSnippetsFolder() => Shell.Open(SnippetStore.UserDirectory);

    // ---- Terminal and tasks

    public IReadOnlyList<Choice> ShellChoices =>
        [new("", Loc.T("Settings.ShellAuto")), .. ViewModels.ShellOption.Available().Select(o => new Choice(o.Id, o.Name))];

    public Choice TerminalShell
    {
        get => ShellChoices.FirstOrDefault(c => c.Value == _s.TerminalShell) ?? ShellChoices[0];
        set
        {
            if (value is null) return;
            _s.TerminalShell = value.Value;
            Save();
            OnPropertyChanged();
        }
    }

    public decimal TerminalFontSize
    {
        get => (decimal)_s.TerminalFontSize;
        set
        {
            _s.TerminalFontSize = (double)Math.Clamp(value, 8, 32);
            Save();
            OnPropertyChanged();
        }
    }

    public bool TerminalCopyOnSelect { get => _s.TerminalCopyOnSelect; set { _s.TerminalCopyOnSelect = value; Save(); OnPropertyChanged(); } }
    public bool SaveBeforeTask { get => _s.SaveBeforeTask; set { _s.SaveBeforeTask = value; Save(); OnPropertyChanged(); } }

    // ---- Game engines

    public string GodotPath { get => _s.GodotPath; set { _s.GodotPath = value?.Trim() ?? ""; Save(); OnPropertyChanged(); } }

    public decimal GodotLspPort
    {
        get => _s.GodotLspPort;
        set
        {
            _s.GodotLspPort = (int)Math.Clamp(value, 1, 65535);
            Save();
            OnPropertyChanged();
        }
    }

    public string UnityEditorLog { get => _s.UnityEditorLog; set { _s.UnityEditorLog = value?.Trim() ?? ""; Save(); OnPropertyChanged(); } }

    public string UnityLogPlaceholder => ViewModels.UnityLog.DefaultPath();

    [RelayCommand]
    private async Task BrowseGodot()
    {
        if (AppHost.Windows.Active is not { } w) return;
        var files = await w.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = "Godot", AllowMultiple = false });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) GodotPath = path;
    }

    private static List<string> Split(string? value) =>
        (value ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // ---- Windows integration

    private bool _isShellRegistered;

    /// <summary>Context menu switch: the registry is the truth (setup checkbox = start value).</summary>
    public bool IsShellRegistered
    {
        get => _isShellRegistered;
        set
        {
            try
            {
                if (value) ShellIntegration.Register(AppPaths.ExecutablePath, Loc.T("Shell.OpenWith"), Loc.T("Shell.OpenFolderWith"));
                else ShellIntegration.Unregister();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                // Policy may block HKCU writes; the switch shows the real state.
            }

            _isShellRegistered = ShellIntegration.IsRegistered();
            OnPropertyChanged();
        }
    }

    // ---- File types

    public ObservableCollection<FileTypeItem> FileTypes { get; }

    public bool FileTypesSupported => FileTypeRegistration.IsSupported;

    [ObservableProperty]
    private string _fileTypesStatus = "";

    /// <summary>Registers the checked groups and removes the unchecked ones (per user, no admin rights).</summary>
    [RelayCommand]
    private void ApplyFileTypes()
    {
        int added = 0, removed = 0;
        try
        {
            foreach (var item in FileTypes)
            {
                if (item.IsChecked && !item.IsRegistered)
                {
                    FileTypeRegistration.Register(AppPaths.ExecutablePath, item.Group.ProgId, Loc.F("FileTypes.TypeName", item.Name), item.Group.Extensions, Loc.T("FileTypes.AppDescription"));
                    added++;
                }
                else if (!item.IsChecked && item.IsRegistered)
                {
                    FileTypeRegistration.Unregister(item.Group.ProgId, item.Group.Extensions);
                    removed++;
                }

                item.IsRegistered = FileTypeRegistration.IsRegistered(item.Group.ProgId);
            }

            FileTypesStatus = Loc.F("FileTypes.Applied", added, removed);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            FileTypesStatus = ex.Message;
        }
    }

    [RelayCommand]
    private void SelectAllFileTypes()
    {
        var all = FileTypes.All(f => f.IsChecked);
        foreach (var f in FileTypes) f.IsChecked = !all;
    }

    [RelayCommand]
    private void OpenDefaultApps() => FileTypeRegistration.OpenDefaultAppsSettings();

    [RelayCommand]
    private void OpenDataFolder() => Shell.Open(AppPaths.DataDirectory);

    [RelayCommand]
    private void ResetEditorDefaults()
    {
        var d = new AppSettings();
        _s.EditorFont = d.EditorFont;
        _s.FontSize = d.FontSize;
        _s.TabSize = d.TabSize;
        _s.InsertSpaces = d.InsertSpaces;
        _s.WordWrap = d.WordWrap;
        _s.ShowLineNumbers = d.ShowLineNumbers;
        _s.HighlightCurrentLine = d.HighlightCurrentLine;
        _s.ShowWhitespace = d.ShowWhitespace;
        _s.ShowEndOfLine = d.ShowEndOfLine;
        _s.ShowColorSwatches = d.ShowColorSwatches;
        _s.BracketHighlight = d.BracketHighlight;
        _s.Folding = d.Folding;
        Editor();
        OnPropertyChanged(string.Empty);
    }
}

public sealed record AboutComponent(string Name, string License, string Url);

/// <summary>About page.</summary>
public sealed partial class AboutViewModel : ObservableObject, IDisposable
{
    /// <summary>Update card (opt-in).</summary>
    public UpdatesViewModel Updates { get; } = new();

    public void Dispose() => Updates.Dispose();

    public string Version => AppHost.Version;

    public string Runtime => $".NET {Environment.Version} · {System.Runtime.InteropServices.RuntimeInformation.OSDescription} · {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}";

    public IReadOnlyList<AboutComponent> Components { get; } =
    [
        new("Avalonia UI", "MIT", "https://github.com/AvaloniaUI/Avalonia"),
        new("AvaloniaEdit", "MIT", "https://github.com/AvaloniaUI/AvaloniaEdit"),
        new("TextMateSharp (+ VS Code grammars & themes)", "MIT", "https://github.com/danipen/TextMateSharp"),
        new("CommunityToolkit.Mvvm", "MIT", "https://github.com/CommunityToolkit/dotnet"),
        new("SkiaSharp / HarfBuzzSharp", "MIT", "https://github.com/mono/SkiaSharp"),
        new(".NET", "MIT", "https://github.com/dotnet/runtime"),
        new("Lucide icons", "ISC", "https://lucide.dev"),
        new("Inter font", "OFL-1.1", "https://rsms.me/inter/"),
        new("Godot grammars (godot-vscode-plugin)", "MIT", "https://github.com/godotengine/godot-vscode-plugin"),
        new("Bootstrap class list & snippets", "MIT", "https://getbootstrap.com"),
        new("Oniguruma (via TextMateSharp)", "BSD-2-Clause", "https://github.com/kkos/oniguruma")
    ];

    [RelayCommand]
    private void OpenUrl(string? url)
    {
        if (url is not null) Shell.OpenWebUrl(url);
    }

    [RelayCommand]
    private void OpenRepository() => Shell.OpenWebUrl(AppHost.RepositoryUrl);

    [RelayCommand]
    private void OpenWebsite() => Shell.OpenWebUrl(AppHost.WebsiteUrl);

    [RelayCommand]
    private void OpenLicenses()
    {
        if (Directory.Exists(AppPaths.LicensesDirectory)) Shell.Open(AppPaths.LicensesDirectory);
        else Shell.OpenWebUrl(AppHost.RepositoryUrl + "/tree/main/licenses");
    }
}
