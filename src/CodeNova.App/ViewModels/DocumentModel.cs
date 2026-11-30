using System.ComponentModel;
using AvaloniaEdit.Document;
using CodeNova.App.Localization;
using CodeNova.App.Services;
using CodeNova.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CodeNova.App.ViewModels;

/// <summary>
/// One open file (or untitled text). Shared by every tab that shows it – a split view shows the same
/// <see cref="TextDocument"/> in two editors, so edits appear in both at once.
/// </summary>
public sealed partial class DocumentModel : ObservableObject
{
    private static int _untitledCounter;
    private bool _pendingChange;

    private DocumentModel(TextDocument document, string? path, EncodingOption encoding, LineEnding eol, bool mixed, long size, DateTime lastWrite)
    {
        Document = document;
        _path = path;
        _encoding = encoding;
        _lineEnding = eol;
        _mixedLineEndings = mixed;
        SizeBytes = size;
        LastWriteUtc = lastWrite;
        _isLarge = size >= AppHost.Settings.LargeFileMb * 1024L * 1024L;
        _language = Languages.ForFile(path);
        if (IsLarge) Document.UndoStack.SizeLimit = 200;
        Document.UndoStack.PropertyChanged += OnUndoStackChanged;
        Document.TextChanged += OnTextChanged;
        Loc.LanguageChanged += OnLanguageChanged;
        if (path is null) UntitledNumber = ++_untitledCounter;
    }

    public TextDocument Document { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    private string? _path;

    [ObservableProperty]
    private EncodingOption _encoding;

    [ObservableProperty]
    private LineEnding _lineEnding;

    [ObservableProperty]
    private bool _mixedLineEndings;

    [ObservableProperty]
    private LanguageInfo _language;

    [ObservableProperty]
    private bool _isDirty;

    /// <summary>Large file mode: no syntax highlighting, no color swatches, no word wrap.</summary>
    [ObservableProperty]
    private bool _isLarge;

    public long SizeBytes { get; private set; }

    /// <summary>Null bytes near the start: probably not a text file.</summary>
    public bool LooksBinary { get; private init; }

    public DateTime LastWriteUtc { get; private set; }

    public int UntitledNumber { get; }

    /// <summary>Number of tabs showing this document; at 0 it is released.</summary>
    public int Users { get; set; }

    public string Title => VirtualTitle ?? (Path is null ? Loc.F("Doc.Untitled", UntitledNumber) : System.IO.Path.GetFileName(Path));

    /// <summary>Read-only document without a file (diff view): never dirty, never saved, not part of hot exit.</summary>
    public string? VirtualTitle { get; private init; }

    public bool IsReadOnly => VirtualTitle is not null;

    /// <summary>Any document was saved (Git status, outline …).</summary>
    public static event Action<DocumentModel>? Saved;

    public string ToolTip => Path ?? Title;

    public static DocumentModel CreateUntitled()
    {
        var settings = AppHost.Settings;
        return new DocumentModel(new TextDocument(), null, TextEncodings.ById(settings.DefaultEncoding),
            LineEndings.Parse(settings.DefaultLineEnding, LineEndings.Platform), false, 0, DateTime.MinValue);
    }

    public static DocumentModel CreateVirtual(string title, string text, string languageId)
    {
        var doc = new DocumentModel(new TextDocument(text), null, TextEncodings.Utf8, LineEndings.Platform, false, 0, DateTime.MinValue)
        {
            VirtualTitle = title
        };
        doc.Document.UndoStack.ClearAll();
        doc.Language = Languages.ById(languageId);
        return doc;
    }

    /// <summary>Reads the file on a worker thread; the TextDocument is created on the UI thread.</summary>
    public static async Task<DocumentModel> LoadAsync(string path)
    {
        var fallback = LineEndings.Parse(AppHost.Settings.DefaultLineEnding, LineEndings.Platform);
        var loaded = await Task.Run(() => TextFile.Load(path, null, fallback));
        var doc = new TextDocument(loaded.Text) { FileName = path };
        return new DocumentModel(doc, path, loaded.Encoding, loaded.LineEnding, loaded.MixedLineEndings, loaded.Length, loaded.LastWriteUtc)
        {
            LooksBinary = loaded.LooksBinary
        };
    }

    private void OnTextChanged(object? sender, EventArgs e) => LivePreview.OnTextChanged(this);

    // "Untitled-1" follows the UI language.
    private void OnLanguageChanged()
    {
        if (Path is null) OnPropertyChanged(nameof(Title));
    }

    /// <summary>A save or reload is running: the external-change check leaves this document alone.</summary>
    public bool IsBusy { get; set; }

    private void OnUndoStackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UndoStack.IsOriginalFile)) UpdateDirty();
    }

    private void UpdateDirty() => IsDirty = VirtualTitle is null && (_pendingChange || !Document.UndoStack.IsOriginalFile || (Path is null && Document.TextLength > 0));

    public void Touch()
    {
        // Untitled documents count as dirty as soon as they have text.
        if (Path is null) UpdateDirty();
    }

    /// <summary>Re-reads the file (optionally with another encoding). Undo history is cleared.</summary>
    public async Task ReloadAsync(EncodingOption? encoding = null)
    {
        if (Path is null) return;
        var fallback = LineEndings.Parse(AppHost.Settings.DefaultLineEnding, LineEndings.Platform);
        var path = Path;
        var loaded = await Task.Run(() => TextFile.Load(path, encoding, fallback));
        Document.Replace(0, Document.TextLength, loaded.Text);
        Document.UndoStack.ClearAll();
        Document.UndoStack.MarkAsOriginalFile();
        Encoding = loaded.Encoding;
        LineEnding = loaded.LineEnding;
        MixedLineEndings = loaded.MixedLineEndings;
        SizeBytes = loaded.Length;
        LastWriteUtc = loaded.LastWriteUtc;
        // The file may have grown into (or shrunk out of) large file mode.
        IsLarge = SizeBytes >= AppHost.Settings.LargeFileMb * 1024L * 1024L;
        Document.UndoStack.SizeLimit = IsLarge ? 200 : int.MaxValue;
        _pendingChange = false;
        UpdateDirty();
        LivePreview.OnSaved(this);
        LspManager.Track(this);
    }

    /// <summary>The file changed on disk since it was loaded or saved.</summary>
    public bool ChangedOnDisk()
    {
        if (Path is null || LastWriteUtc == DateTime.MinValue) return false;
        try
        {
            return File.Exists(Path) && File.GetLastWriteTimeUtc(Path) != LastWriteUtc;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>"Keep my version": do not ask again for this change on disk.</summary>
    public void AcknowledgeDiskChange()
    {
        try
        {
            if (Path is not null && File.Exists(Path)) LastWriteUtc = File.GetLastWriteTimeUtc(Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public bool MissingOnDisk() =>Path is not null && LastWriteUtc != DateTime.MinValue && !File.Exists(Path);

    /// <summary>Saves to <paramref name="path"/> (or the current path). The caller checks unrepresentable characters first.</summary>
    public void Save(string? path = null)
    {
        path ??= Path ?? throw new InvalidOperationException("No path.");
        if (AppHost.Settings.TrimTrailingWhitespaceOnSave && !IsLarge) Editor.EditorActions.TrimTrailingWhitespace(Document);
        var text = Document.Text;
        LastWriteUtc = TextFile.Save(path, text, Encoding);
        SizeBytes = new FileInfo(path).Length;
        if (Path != path)
        {
            Path = path;
            Document.FileName = path;
            Language = Languages.ForFile(path);
        }

        Document.UndoStack.MarkAsOriginalFile();
        _pendingChange = false;
        UpdateDirty();
        LivePreview.OnSaved(this);
        LspManager.OnSaved(this);
        CssClassIndex.Invalidate(path);
        Saved?.Invoke(this);
    }

    /// <summary>"Save with encoding": takes effect on the next save; the document counts as changed.</summary>
    public void ChangeEncoding(EncodingOption encoding)
    {
        if (encoding == Encoding) return;
        Encoding = encoding;
        _pendingChange = true;
        UpdateDirty();
    }

    public void ConvertLineEndings(LineEnding target)
    {
        var text = Document.Text;
        var normalized = LineEndings.Normalize(text, target);
        if (normalized != text)
        {
            Document.Replace(0, Document.TextLength, normalized);
        }

        if (LineEnding != target || MixedLineEndings)
        {
            _pendingChange = true;
        }

        LineEnding = target;
        MixedLineEndings = false;
        UpdateDirty();
    }

    public void Release()
    {
        Document.UndoStack.PropertyChanged -= OnUndoStackChanged;
        Document.TextChanged -= OnTextChanged;
        Loc.LanguageChanged -= OnLanguageChanged;
        LivePreview.OnClosed(this);
        LspManager.Untrack(this);
    }
}

/// <summary>Registry of open documents (one model per file across all windows).</summary>
public static class DocumentManager
{
    private static readonly Dictionary<string, DocumentModel> Open = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public static string Normalize(string path) => System.IO.Path.GetFullPath(path);

    public static DocumentModel? Find(string path) => Open.GetValueOrDefault(Normalize(path));

    public static void Register(DocumentModel doc)
    {
        if (doc.Path is not null) Open[Normalize(doc.Path)] = doc;
    }

    public static void Rename(DocumentModel doc, string? oldPath)
    {
        if (oldPath is not null) Open.Remove(Normalize(oldPath));
        Register(doc);
    }

    public static void Unregister(DocumentModel doc)
    {
        if (doc.Path is not null && Open.TryGetValue(Normalize(doc.Path), out var d) && ReferenceEquals(d, doc)) Open.Remove(Normalize(doc.Path));
    }

    public static IEnumerable<DocumentModel> All => Open.Values;
}
