using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.TextMate;
using CodeNova.App.Services;
using CodeNova.App.ViewModels;
using CodeNova.Core.Text;

namespace CodeNova.App.Editor;

/// <summary>
/// The editor of one tab: AvaloniaEdit (virtualized – only visible lines are rendered) with TextMate highlighting,
/// color swatches with an inline color picker, bracket highlighting and the settings of CodeNova.
/// </summary>
public sealed class CodeEditor : Panel, IDisposable
{
    /// <summary>App-wide zoom (Ctrl + mouse wheel, Ctrl +/-), added to the font size of every editor.</summary>
    public static double ZoomDelta { get; private set; }

    public static event Action? ZoomChanged;

    public static void Zoom(int steps)
    {
        ZoomDelta = steps == 0 ? 0 : Math.Clamp(ZoomDelta + steps, -8, 24);
        ZoomChanged?.Invoke();
    }

    private readonly ColorSwatchGenerator _swatches;
    private readonly BracketHighlighter _brackets;
    private readonly Popup _colorPopup;
    private readonly ColorView _colorView;
    private TextMate.Installation? _textMate;
    private bool _textMateDark;
    private DocumentModel? _doc;
    private TextAnchor? _colorAnchor;
    private ColorMatch? _colorMatch;
    private bool _updatingColor;
    private bool _colorEditStarted;
    private bool _swatchesInstalled;
    private AvaloniaEdit.Folding.FoldingManager? _folding;
    private readonly GitGutterMargin _gitMargin = new();
    private readonly OverviewRuler _ruler = new();
    private readonly Avalonia.Threading.DispatcherTimer _gitTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly Avalonia.Threading.DispatcherTimer _symbolTimer = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private readonly Avalonia.Threading.DispatcherTimer _rulerTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private int _gitVersion;
    private bool _disposed;
    private int _symbolVersion;

    /// <summary>Symbols of the document (breadcrumbs, outline); refreshed after a pause in typing.</summary>
    public IReadOnlyList<Core.Lsp.LspSymbol> Symbols { get; private set; } = [];

    public event Action? SymbolsChanged;

    /// <summary>Number of open outline panels: symbols are only computed when someone shows them.</summary>
    public static int OutlineViewers { get; set; }

    private bool WantsSymbols => _doc is { IsLarge: false } && (AppHost.Settings.Breadcrumbs || OutlineViewers > 0);

    private bool WantsGit => _doc is { IsLarge: false, Path: not null, IsReadOnly: false } && AppHost.Settings.GitGutter && GitService.Enabled;
    private readonly Avalonia.Threading.DispatcherTimer _foldTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };

    public CodeEditor()
    {
        Editor = new TextEditor
        {
            ShowLineNumbers = true,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(4, 0, 0, 0)
        };
        Editor.Options.EnableHyperlinks = false;
        Editor.Options.EnableEmailHyperlinks = false;
        Editor.Options.AllowScrollBelowDocument = true;
        Editor.Options.EnableRectangularSelection = true;
        Children.Add(Editor);
        // Over the vertical scroll bar: marks for problems, Git changes and the caret.
        Children.Add(_ruler);
        Editor.TextArea.LeftMargins.Insert(Math.Min(1, Editor.TextArea.LeftMargins.Count), _gitMargin);

        _swatches = new ColorSwatchGenerator(OpenColorPicker);
        _brackets = new BracketHighlighter(Editor);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_brackets);

        _colorView = new ColorView
        {
            IsAlphaEnabled = true,
            IsColorPaletteVisible = false,
            Width = 300
        };
        _colorView.ColorChanged += OnPickerColorChanged;
        _colorPopup = new Popup
        {
            PlacementTarget = Editor,
            Placement = PlacementMode.Pointer,
            IsLightDismissEnabled = true,
            Child = new Border
            {
                Padding = new Thickness(8),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Child = _colorView
            }
        };
        _colorPopup.Closed += (_, _) => EndColorEdit();
        Children.Add(_colorPopup);

        Editor.TextArea.Caret.PositionChanged += OnCaretChanged;
        Editor.TextArea.SelectionChanged += OnCaretChanged;
        Editor.AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        Editor.TextArea.TextEntered += (_, _) => _doc?.Touch();

        Assist = new EditorAssist(this);
        _foldTimer.Tick += (_, _) =>
        {
            _foldTimer.Stop();
            UpdateFoldings();
        };
        _gitTimer.Tick += async (_, _) =>
        {
            _gitTimer.Stop();
            await UpdateGitAsync();
        };
        _symbolTimer.Tick += async (_, _) =>
        {
            _symbolTimer.Stop();
            await UpdateSymbolsAsync();
        };
        _rulerTimer.Tick += (_, _) =>
        {
            _rulerTimer.Stop();
            UpdateRuler();
        };
        Editor.TextChanged += (_, _) =>
        {
            if (WantsGit) Restart(_gitTimer);
            if (WantsSymbols) Restart(_symbolTimer);
            if (_ruler.IsVisible) Restart(_rulerTimer);
        };
        GitService.StatusChanged += OnGitStatus;
        Problems.FileChanged += OnProblemsChanged;
        Editor.TextChanged += (_, _) =>
        {
            if (_folding is null) return;
            _foldTimer.Stop();
            _foldTimer.Start();
        };

        AppHost.Theme.Changed += ApplyTheme;
        AppHost.EditorSettingsChanged += ApplySettings;
        ZoomChanged += ApplySettings;
    }

    public TextEditor Editor { get; }

    /// <summary>Completion, snippets, hover, diagnostics and go to definition.</summary>
    public EditorAssist Assist { get; }

    public event Action? CaretMoved;

    public DocumentModel? Document => _doc;

    public void Attach(DocumentModel doc)
    {
        _doc = doc;
        Editor.Document = doc.Document;
        Editor.IsReadOnly = doc.IsReadOnly;
        ApplySettings();
        ApplyLanguage();
        ApplyTheme();
    }

    public void FocusEditor() => Avalonia.Threading.Dispatcher.UIThread.Post(() => Editor.TextArea.Focus(), Avalonia.Threading.DispatcherPriority.Loaded);

    private static void Restart(Avalonia.Threading.DispatcherTimer t)
    {
        t.Stop();
        t.Start();
    }

    private void OnGitStatus(string root)
    {
        if (WantsGit && _doc?.Path is { } p && p.StartsWith(root, StringComparison.OrdinalIgnoreCase)) Restart(_gitTimer);
    }

    private void OnProblemsChanged(string path)
    {
        if (_ruler.IsVisible && _doc?.Path is { } p && string.Equals(System.IO.Path.GetFullPath(p), path, StringComparison.OrdinalIgnoreCase)) Restart(_rulerTimer);
    }

    /// <summary>Gutter marks against Git HEAD (diff on a worker thread; skipped for large files and files outside a repository).</summary>
    private async Task UpdateGitAsync()
    {
        var version = ++_gitVersion;
        if (_disposed || Editor.Document is null) return;
        if (!WantsGit || _doc?.Path is not { } path || Core.Git.GitRepo.FindRoot(path) is not { } root)
        {
            _gitMargin.Changes = [];
            UpdateRuler();
            return;
        }

        try
        {
            var head = await GitService.HeadTextAsync(root, path);
            if (version != _gitVersion || _disposed || Editor.Document is null) return;
            var text = Editor.Document.Text;
            var changes = head is null ? new List<Core.Git.LineChange>() : await Task.Run(() => Core.Git.LineDiff.Compute(head, text));
            if (version != _gitVersion) return;
            _gitMargin.Changes = changes;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _gitMargin.Changes = [];
        }

        UpdateRuler();
    }

    private async Task UpdateSymbolsAsync()
    {
        var version = ++_symbolVersion;
        if (_disposed || Editor.Document is null) return;
        if (!WantsSymbols)
        {
            if (Symbols.Count == 0) return;
            Symbols = [];
            SymbolsChanged?.Invoke();
            return;
        }

        var list = await Assist.SymbolsAsync();
        if (version != _symbolVersion || _disposed) return;
        Symbols = list;
        SymbolsChanged?.Invoke();
    }

    /// <summary>Asks for symbols now (breadcrumbs or the outline became visible).</summary>
    public void RequestSymbols() => Restart(_symbolTimer);

    /// <summary>Symbols around a position, outermost first (from the server's full ranges, else the nearest one above).</summary>
    public IReadOnlyList<Core.Lsp.LspSymbol> SymbolPathAt(int line)
    {
        var zero = line - 1;
        var withRange = Symbols.Where(s => s.FullRange is not null).ToList();
        if (withRange.Count > 0)
            return withRange.Where(s => s.FullRange is { } r && r.Start.Line <= zero && r.End.Line >= zero).OrderBy(s => s.Depth).ToList();
        var nearest = Symbols.LastOrDefault(s => s.Range.Start.Line <= zero);
        return nearest is null ? [] : [nearest];
    }

    private void UpdateRuler()
    {
        // Timers can fire after the tab was closed or its document detached: nothing to draw then.
        if (_disposed || Editor.Document is null)
        {
            _ruler.IsVisible = false;
            return;
        }

        _ruler.IsVisible = AppHost.Settings.OverviewRuler && _doc is { IsLarge: false };
        if (!_ruler.IsVisible) return;
        var theme = AppHost.Theme;
        var marks = new List<(int, IBrush)>();
        foreach (var c in _gitMargin.Changes)
            marks.Add((c.Line, c.Kind switch { Core.Git.LineChangeKind.Added => _gitMargin.AddedBrush, Core.Git.LineChangeKind.Modified => _gitMargin.ModifiedBrush, _ => _gitMargin.DeletedBrush }));
        if (_doc?.Path is { } p)
        {
            foreach (var d in Problems.ForFile(p))
                marks.Add((d.Range.Start.Line + 1, d.Severity == Core.Lsp.DiagnosticSeverity.Error ? theme.Brush("DangerText") : d.Severity == Core.Lsp.DiagnosticSeverity.Warning ? theme.Brush("WarningText") : theme.Brush("AccentText")));
        }

        _ruler.Marks = marks;
        _ruler.LineCount = Editor.Document.LineCount;
        _ruler.CaretLine = Editor.TextArea.Caret.Line;
        _ruler.CaretBrush = theme.Brush("TextSecondary");
        _ruler.InvalidateVisual();
    }

    private void OnCaretChanged(object? sender, EventArgs e)
    {
        if (_disposed || Editor.Document is null) return;
        if (_ruler.IsVisible && _ruler.CaretLine != Editor.TextArea.Caret.Line)
        {
            _ruler.CaretLine = Editor.TextArea.Caret.Line;
            _ruler.InvalidateVisual();
        }

        _brackets.Update();
        CaretMoved?.Invoke();
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if ((e.KeyModifiers & KeyModifiers.Control) == 0) return;
        Zoom(e.Delta.Y > 0 ? 1 : -1);
        e.Handled = true;
    }

    /// <summary>Grammar of the document language; none in large file mode.</summary>
    public void ApplyLanguage()
    {
        if (_doc is null) return;
        var scope = _doc.IsLarge ? null : _doc.Language.Scope;
        if (scope is null)
        {
            _textMate?.Dispose();
            _textMate = null;
        }
        else
        {
            try
            {
                if (_textMate is null)
                {
                    _textMateDark = AppHost.Theme.IsDark;
                    _textMate = Editor.InstallTextMate(Languages.Registry(_textMateDark));
                }

                _textMate.SetGrammar(scope);
            }
            catch (Exception ex)
            {
                // A broken grammar must never stop the editor: fall back to plain text.
                System.Diagnostics.Trace.WriteLine("TextMate: " + ex.Message);
                _textMate?.Dispose();
                _textMate = null;
            }
        }

        var ext = _doc.Path is null ? null : Path.GetExtension(_doc.Path);
        _swatches.Options = ColorLiterals.OptionsFor(ext);
        UpdateSwatches();
        Assist.OnAttached();
        ApplyFolding();
        _gitMargin.IsVisible = WantsGit;
        if (WantsGit) Restart(_gitTimer);
        else _gitMargin.Changes = [];
        if (WantsSymbols) Restart(_symbolTimer);
        UpdateRuler();
        Editor.TextArea.TextView.Redraw();
    }

    /// <summary>Folding margin (braces, indentation or tags by language; off in large file mode or when disabled).</summary>
    private void ApplyFolding()
    {
        var want = AppHost.Settings.Folding && _doc is { IsLarge: false };
        if (want && _folding is null) _folding = AvaloniaEdit.Folding.FoldingManager.Install(Editor.TextArea);
        else if (!want && _folding is not null)
        {
            AvaloniaEdit.Folding.FoldingManager.Uninstall(_folding);
            _folding = null;
        }

        UpdateFoldings();
    }

    private void UpdateFoldings()
    {
        if (_folding is null || _doc is null || _disposed || Editor.Document is null) return;
        try
        {
            var kind = Folding.KindFor(_doc.Language.Id);
            var regions = Folding.Compute(Editor.Document.Text, kind, AppHost.Settings.TabSize);
            var foldings = regions
                .Where(r => r.End <= Editor.Document.TextLength && r.Start < r.End)
                .Select(r => new AvaloniaEdit.Folding.NewFolding(r.Start, r.End) { Name = r.IsRegion ? "…" : "⋯" });
            _folding.UpdateFoldings(foldings, -1);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Folding is a convenience – never let it disturb editing.
        }
    }

    /// <summary>Folds / unfolds everything (View menu).</summary>
    public void FoldAll(bool fold)
    {
        if (_folding is null) return;
        foreach (var f in _folding.AllFoldings) f.IsFolded = fold;
    }

    private void UpdateSwatches()
    {
        var want = AppHost.Settings.ShowColorSwatches && _doc is { IsLarge: false };
        var generators = Editor.TextArea.TextView.ElementGenerators;
        if (want && !_swatchesInstalled) generators.Add(_swatches);
        if (!want && _swatchesInstalled) generators.Remove(_swatches);
        _swatchesInstalled = want;
    }

    public void ApplySettings()
    {
        var s = AppHost.Settings;
        var large = _doc?.IsLarge == true;
        Editor.FontFamily = new FontFamily(s.EditorFont);
        Editor.FontSize = Math.Clamp(s.FontSize + ZoomDelta, 6, 72);
        Editor.ShowLineNumbers = s.ShowLineNumbers;
        Editor.WordWrap = s.WordWrap && !large;
        Editor.Options.IndentationSize = s.TabSize;
        Editor.Options.ConvertTabsToSpaces = s.InsertSpaces;
        Editor.Options.ShowSpaces = s.ShowWhitespace;
        Editor.Options.ShowTabs = s.ShowWhitespace;
        Editor.Options.ShowEndOfLine = s.ShowEndOfLine;
        Editor.Options.HighlightCurrentLine = s.HighlightCurrentLine;
        _brackets.Enabled = s.BracketHighlight && !large;
        if (_doc is not null && (_folding is not null) != (s.Folding && !large)) ApplyFolding();
        if (_doc is not null)
        {
            _gitMargin.IsVisible = WantsGit;
            if (WantsGit) Restart(_gitTimer);
            if (WantsSymbols) RequestSymbols();
            UpdateRuler();
        }
        _brackets.Update();
        _swatches.Size = Math.Round(Editor.FontSize * 0.78);
        UpdateSwatches();
        Editor.TextArea.TextView.Redraw();
    }

    public void ApplyTheme()
    {
        var theme = AppHost.Theme;
        Editor.Background = theme.Brush("BgEditor");
        Editor.Foreground = theme.Brush("TextPrimary");
        Editor.LineNumbersForeground = theme.Brush("LineNumber");
        Editor.TextArea.SelectionBrush = theme.Brush("Selection");
        Editor.TextArea.SelectionBorder = null;
        Editor.TextArea.SelectionForeground = null;
        Editor.TextArea.Caret.CaretBrush = theme.Brush("AccentText");
        Editor.TextArea.TextView.CurrentLineBackground = theme.Brush("CurrentLine");
        Editor.TextArea.TextView.CurrentLineBorder = new Pen(theme.Brush("CurrentLine"));
        Editor.TextArea.TextView.NonPrintableCharacterBrush = theme.Brush("Whitespace");
        _brackets.Brush = theme.Brush("Bracket");
        _swatches.BorderBrush = theme.Brush("TextSecondary");
        // Git marks: theme tokens instead of fixed GitHub-dark colors (were too pale on Light).
        _gitMargin.AddedBrush = theme.Brush("SuccessText");
        _gitMargin.DeletedBrush = theme.Brush("DangerText");
        _gitMargin.ModifiedBrush = new SolidColorBrush(Color.Parse(theme.IsDark ? "#4C9AFF" : "#2462D0"));
        _gitMargin.InvalidateVisual();
        if (_ruler.IsVisible) Restart(_rulerTimer);
        // Folding arrows and lines in theme colors.
        Editor.TextArea.SetValue(AvaloniaEdit.Folding.FoldingMargin.FoldingMarkerBrushProperty, theme.Brush("TextSecondary"));
        Editor.TextArea.SetValue(AvaloniaEdit.Folding.FoldingMargin.FoldingMarkerBackgroundBrushProperty, theme.Brush("BgEditor"));
        Editor.TextArea.SetValue(AvaloniaEdit.Folding.FoldingMargin.SelectedFoldingMarkerBrushProperty, theme.Brush("AccentText"));
        Editor.TextArea.SetValue(AvaloniaEdit.Folding.FoldingMargin.SelectedFoldingMarkerBackgroundBrushProperty, theme.Brush("BgEditor"));
        Assist.ApplyTheme();
        if (_colorPopup.Child is Border b)
        {
            b.Background = theme.Brush("SurfaceCard");
            b.BorderBrush = theme.Brush("Border");
        }

        if (_textMate is not null && _textMateDark != theme.IsDark)
        {
            _textMateDark = theme.IsDark;
            var registry = Languages.Registry(_textMateDark);
            _textMate.SetTheme(registry.LoadTheme(Languages.ThemeFor(_textMateDark)));
        }

        Editor.TextArea.TextView.Redraw();
    }

    // ---- Color picker for color literals

    private void OpenColorPicker(TextAnchor anchor, Control swatch)
    {
        var doc = Editor.Document;
        if (anchor.IsDeleted) return;
        var offset = anchor.Offset;
        var line = doc.GetLineByOffset(offset);
        var text = doc.GetText(offset, Math.Min(64, line.EndOffset - offset));
        var match = ColorLiterals.FindFirst(text, 0, text.Length, _swatches.Options);
        if (match is null || match.Index != 0) return;

        _colorAnchor = anchor;
        _colorMatch = match;
        _updatingColor = true;
        _colorView.Color = Color.FromArgb(match.Color.A, match.Color.R, match.Color.G, match.Color.B);
        _updatingColor = false;
        _colorEditStarted = false;
        _colorPopup.IsOpen = true;
    }

    private void OnPickerColorChanged(object? sender, ColorChangedEventArgs e)
    {
        if (_updatingColor || _colorAnchor is null || _colorMatch is null || _colorAnchor.IsDeleted) return;
        var c = e.NewColor;
        var replacement = ColorLiterals.Format(new Rgba(c.R, c.G, c.B, c.A), _colorMatch.Format, _colorMatch.Upper, _colorMatch.Argb);
        var offset = _colorAnchor.Offset;
        var doc = Editor.Document;
        if (offset + _colorMatch.Length > doc.TextLength) return;
        // One undo step per picker session, but never an undo group that stays open (Ctrl+Z would throw):
        // the first change opens and closes a group, later changes continue it.
        if (_colorEditStarted) doc.UndoStack.StartContinuedUndoGroup();
        else doc.UndoStack.StartUndoGroup();
        try
        {
            doc.Replace(offset, _colorMatch.Length, replacement);
        }
        finally
        {
            doc.UndoStack.EndUndoGroup();
        }

        _colorEditStarted = true;
        _colorMatch = _colorMatch with { Length = replacement.Length };
    }

    private void EndColorEdit()
    {
        _colorAnchor = null;
        _colorMatch = null;
        _colorEditStarted = false;
    }

    public void Dispose()
    {
        AppHost.Theme.Changed -= ApplyTheme;
        AppHost.EditorSettingsChanged -= ApplySettings;
        ZoomChanged -= ApplySettings;
        EndColorEdit();
        _disposed = true;
        Assist.Dispose();
        _foldTimer.Stop();
        _gitTimer.Stop();
        _symbolTimer.Stop();
        _rulerTimer.Stop();
        GitService.StatusChanged -= OnGitStatus;
        Problems.FileChanged -= OnProblemsChanged;
        SymbolsChanged = null;
        CaretMoved = null;
        if (_folding is not null) AvaloniaEdit.Folding.FoldingManager.Uninstall(_folding);
        _folding = null;
        _textMate?.Dispose();
        _textMate = null;
        Editor.TextArea.Caret.PositionChanged -= OnCaretChanged;
        Editor.TextArea.SelectionChanged -= OnCaretChanged;
        Editor.Document = null;
    }
}
