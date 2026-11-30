using System.Text.Json;
using System.Text.Json.Serialization;

namespace CodeNova.Core.Settings;

/// <summary>Open files of one window, restored on the next start.</summary>
public sealed class WindowSession
{
    public string? Folder { get; set; }
    public List<string> Files { get; set; } = [];
    public List<string> SecondGroup { get; set; } = [];
    public bool SplitDown { get; set; }
    public string? Active { get; set; }
    public List<PreviewSession> Previews { get; set; } = [];
    /// <summary>Unsaved documents kept by hot exit.</summary>
    public List<DocumentBackup> Backups { get; set; } = [];
}

/// <summary>Unsaved text of a document (hot exit): the text lives in a file of the backups folder.</summary>
public sealed class DocumentBackup
{
    /// <summary>File of the document; null for an untitled one.</summary>
    public string? Path { get; set; }
    public string File { get; set; } = "";
    public int Group { get; set; }
    public string? Encoding { get; set; }
}

/// <summary>An open live preview tab (restored with the session).</summary>
public sealed class PreviewSession
{
    public string Root { get; set; } = "";
    public string? Url { get; set; }
    public int Group { get; set; }
    public int Width { get; set; }
}

public sealed class WindowPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; } = 1360;
    public double Height { get; set; } = 860;
    public bool Maximized { get; set; } = true;
}

/// <summary>All settings of CodeNova, stored as settings.json in the data folder.</summary>
public sealed class AppSettings
{
    public const string DefaultAccent = "#0891B2";
    public const string DefaultFont = "Cascadia Code, Cascadia Mono, Consolas, JetBrains Mono, DejaVu Sans Mono, Menlo, monospace";

    [JsonIgnore]
    public string? FilePath { get; private set; }

    // Appearance
    public string Language { get; set; } = "en";
    public string Theme { get; set; } = "Dark"; // Dark, Light, System
    public string Accent { get; set; } = DefaultAccent;
    /// <summary>Use the Windows accent color instead of <see cref="Accent"/> (follows changes live).</summary>
    public bool SystemAccent { get; set; }
    /// <summary>Smooth transitions when panels, side bar and tabs change.</summary>
    public bool Animations { get; set; } = true;
    /// <summary>Hint lines (round "i" + text) under settings.</summary>
    public bool ShowHints { get; set; }
    /// <summary>Windows 11 transparency (Mica backdrop behind side bar and panels).</summary>
    public bool Transparency { get; set; }
    /// <summary>Activity bar buttons (the panels stay reachable via menu and shortcuts).</summary>
    public bool ActivityExplorer { get; set; } = true;
    public bool ActivityOutline { get; set; } = true;
    public bool ActivitySearch { get; set; } = true;
    public bool ActivityTerminal { get; set; } = true;
    public bool ActivityScm { get; set; } = true;
    /// <summary>Off until extensions are complete.</summary>
    public bool ActivityExtensions { get; set; }
    /// <summary>Marks for errors, warnings, Git changes and the caret on the vertical scroll bar.</summary>
    public bool OverviewRuler { get; set; } = true;
    /// <summary>Path › symbol bar above the editor.</summary>
    public bool Breadcrumbs { get; set; } = true;
    /// <summary>Git status in the explorer, change marks in the gutter, source control panel.</summary>
    public bool Git { get; set; } = true;
    public bool GitGutter { get; set; } = true;
    /// <summary>Alt+click in the live preview opens the element's source.</summary>
    public bool PreviewClickToSource { get; set; } = true;
    /// <summary>Opt-in: look for a newer release on GitHub (never on by default).</summary>
    public bool CheckForUpdates { get; set; }
    public DateTime? LastUpdateCheck { get; set; }
    /// <summary>Setup choice already applied (install time stamp from the registry).</summary>
    public string? SetupStamp { get; set; }

    // Editor
    public string EditorFont { get; set; } = DefaultFont;
    public double FontSize { get; set; } = 14;
    public int TabSize { get; set; } = 4;
    public bool InsertSpaces { get; set; } = true;
    public bool WordWrap { get; set; }
    public bool ShowLineNumbers { get; set; } = true;
    public bool HighlightCurrentLine { get; set; } = true;
    public bool ShowWhitespace { get; set; }
    public bool ShowEndOfLine { get; set; }
    public bool ShowColorSwatches { get; set; } = true;
    public bool BracketHighlight { get; set; } = true;
    public bool Folding { get; set; } = true;

    // Files
    public string DefaultEncoding { get; set; } = "utf-8";
    public string DefaultLineEnding { get; set; } = OperatingSystem.IsWindows() ? "CRLF" : "LF";
    /// <summary>From this size on, files open in large file mode (no syntax highlighting, no color swatches, no word wrap).</summary>
    public int LargeFileMb { get; set; } = 50;
    public bool TrimTrailingWhitespaceOnSave { get; set; }
    public bool RestoreSession { get; set; } = true;
    /// <summary>Hot exit: closing the last window keeps unsaved and untitled documents (no "save?" question).</summary>
    public bool HotExit { get; set; } = true;
    public bool SingleInstance { get; set; } = true;

    // Live preview
    /// <summary>Live edit: the preview follows unsaved changes while typing (otherwise it updates on save).</summary>
    public bool PreviewWhileTyping { get; set; } = true;
    public int PreviewDelayMs { get; set; } = 300;
    /// <summary>Folder → URL of an external host (e.g. a WEBit site like http://shop.test); the preview shows that URL.</summary>
    public Dictionary<string, string> PreviewHosts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Completion and language servers
    public bool AutoCompletion { get; set; } = true;
    public bool WordCompletion { get; set; } = true;
    public bool Emmet { get; set; } = true;
    public bool AutoClosePairs { get; set; } = true;
    public bool LspEnabled { get; set; } = true;
    public bool ShowDiagnostics { get; set; } = true;
    /// <summary>Server ids that must not start.</summary>
    public List<string> LspDisabled { get; set; } = [];
    /// <summary>Server id → own command line (overrides the PATH lookup).</summary>
    public Dictionary<string, string> LspCommands { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Language picker
    /// <summary>Extension (".inc") → language id chosen by hand; used the next time such a file opens.</summary>
    public Dictionary<string, string> LanguageByExtension { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> RecentLanguages { get; set; } = [];

    // Terminal and tasks
    /// <summary>Empty = PowerShell 7 / Windows PowerShell / cmd (Windows), $SHELL elsewhere.</summary>
    public string TerminalShell { get; set; } = "";
    public double TerminalFontSize { get; set; } = 13;
    public bool TerminalCopyOnSelect { get; set; }
    public bool SaveBeforeTask { get; set; } = true;

    // Game engines
    /// <summary>Godot executable (empty = "godot" from PATH).</summary>
    public string GodotPath { get; set; } = "";
    public int GodotLspPort { get; set; } = 6005;
    public bool HideUnityMeta { get; set; } = true;
    /// <summary>Unity Editor.log (empty = default location).</summary>
    public string UnityEditorLog { get; set; } = "";

    // Explorer and search
    public List<string> ExplorerHidden { get; set; } = [".git", ".vs", ".idea", "__pycache__", ".DS_Store", "Thumbs.db", "desktop.ini"];
    public List<string> SearchSkipFolders { get; set; } = [".git", ".vs", ".idea", "node_modules", "bin", "obj"];
    public int SearchMaxFileMb { get; set; } = 10;

    // Layout
    public bool SidebarVisible { get; set; } = true;
    public double SidebarWidth { get; set; } = 260;
    public double BottomPanelHeight { get; set; } = 240;
    public WindowPlacement Window { get; set; } = new();

    // History
    public List<string> RecentFiles { get; set; } = [];
    public List<string> RecentFolders { get; set; } = [];
    public List<WindowSession> Session { get; set; } = [];

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static AppSettings Load(string path)
    {
        AppSettings settings;
        try
        {
            settings = File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new AppSettings() : new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Broken file: keep a copy and start with defaults.
            try
            {
                if (File.Exists(path)) File.Copy(path, path + ".broken", true);
            }
            catch (Exception copyEx) when (copyEx is IOException or UnauthorizedAccessException)
            {
            }

            settings = new AppSettings();
        }

        settings.FilePath = path;
        settings.Sanitize();
        return settings;
    }

    private void Sanitize()
    {
        FontSize = Math.Clamp(FontSize, 6, 48);
        TabSize = Math.Clamp(TabSize, 1, 16);
        LargeFileMb = Math.Clamp(LargeFileMb, 1, 700);
        SearchMaxFileMb = Math.Clamp(SearchMaxFileMb, 1, 500);
        SidebarWidth = Math.Clamp(SidebarWidth, 160, 800);
        PreviewDelayMs = Math.Clamp(PreviewDelayMs, 50, 5000);
        BottomPanelHeight = Math.Clamp(BottomPanelHeight, 100, 900);
        TerminalFontSize = Math.Clamp(TerminalFontSize, 8, 32);
        GodotLspPort = Math.Clamp(GodotLspPort, 1, 65535);
        // Dictionaries from JSON lose the case-insensitive comparer.
        PreviewHosts = new Dictionary<string, string>(PreviewHosts ?? [], StringComparer.OrdinalIgnoreCase);
        LspCommands = new Dictionary<string, string>(LspCommands ?? [], StringComparer.OrdinalIgnoreCase);
        LanguageByExtension = new Dictionary<string, string>(LanguageByExtension ?? [], StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(EditorFont)) EditorFont = DefaultFont;
        if (string.IsNullOrWhiteSpace(Accent)) Accent = DefaultAccent;
    }

    public void Save()
    {
        if (FilePath is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            File.Move(temp, FilePath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are best effort.
        }
    }

    public static void AddRecent(List<string> list, string path, int max = 15)
    {
        list.RemoveAll(p => string.Equals(p, path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
        list.Insert(0, path);
        if (list.Count > max) list.RemoveRange(max, list.Count - max);
    }
}
