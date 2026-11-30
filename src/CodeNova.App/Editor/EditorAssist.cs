using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using CodeNova.App.Localization;
using CodeNova.App.Services;
using CodeNova.App.ViewModels;
using CodeNova.App.Views;
using CodeNova.Core.Lsp;
using CodeNova.Core.Text;
using CodeNova.Core.Web;

namespace CodeNova.App.Editor;

/// <summary>
/// Code intelligence of one editor: completion (language server, snippets, CSS classes, words), snippet tab stops,
/// Emmet, auto-closing pairs, hover (diagnostics, server info, image preview), signature help, go to definition
/// (F12 / Ctrl+click) and diagnostic squiggles. Everything is optional: without a server the editor still offers
/// snippets, words, Emmet and file links.
/// </summary>
public sealed partial class EditorAssist : IDisposable
{
    private readonly CodeEditor _owner;
    private readonly TextEditor _editor;
    private readonly DiagnosticRenderer _diagnostics;
    private readonly Popup _hover;
    private readonly Popup _signature;
    private readonly DispatcherTimer _autoTimer;
    private CompletionWindow? _completion;
    private CancellationTokenSource? _requestCts;
    private CancellationTokenSource? _hoverCts;
    private SnippetSession? _session;
    private TextAnchor? _autoClosed;
    private string? _pendingTrigger;
    private int _signatureLine = -1;

    /// <summary>Set by Dispose: awaited work that comes back later must not touch the detached editor.</summary>
    private bool _disposed;

    private bool Gone => _disposed || _editor.Document is null;

    private static readonly HashSet<string> HtmlLike = new(StringComparer.OrdinalIgnoreCase)
    {
        "html", "php", "vue", "razor", "aspnetcorerazor", "handlebars", "django-html", "blade", "twig", "javascriptreact", "typescriptreact", "xml", "svelte"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico" };

    public EditorAssist(CodeEditor owner)
    {
        _owner = owner;
        _editor = owner.Editor;
        _diagnostics = new DiagnosticRenderer(_editor.TextArea.TextView);
        _editor.TextArea.TextView.BackgroundRenderers.Add(_diagnostics);

        _hover = new Popup
        {
            PlacementTarget = _editor.TextArea.TextView,
            Placement = PlacementMode.Pointer,
            IsLightDismissEnabled = false,
            IsHitTestVisible = false
        };
        _signature = new Popup
        {
            PlacementTarget = _editor.TextArea.TextView,
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.TopLeft,
            PlacementGravity = PopupGravity.TopRight,
            IsLightDismissEnabled = false,
            IsHitTestVisible = false
        };
        owner.Children.Add(_hover);
        owner.Children.Add(_signature);

        _autoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _autoTimer.Tick += (_, _) =>
        {
            _autoTimer.Stop();
            _ = ShowCompletionAsync(_pendingTrigger, explicitRequest: false);
        };

        var area = _editor.TextArea;
        area.TextEntering += OnTextEntering;
        area.TextEntered += OnTextEntered;
        area.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        area.TextView.PointerHover += OnPointerHover;
        area.TextView.PointerHoverStopped += OnPointerHoverStopped;
        area.TextView.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        area.Caret.PositionChanged += OnCaretChanged;
        Problems.FileChanged += OnDiagnosticsChanged;
    }

    private DocumentModel? Doc => _owner.Document;

    private TextArea Area => _editor.TextArea;

    private TextDocument Text => _editor.Document;

    private string LanguageId => Doc?.Language.Id ?? "plaintext";

    private bool IsHtmlLike => HtmlLike.Contains(LanguageId);

    public void ApplyTheme()
    {
        var theme = AppHost.Theme;
        _diagnostics.ErrorBrush = theme.Brush("DangerText");
        _diagnostics.WarningBrush = theme.Brush("WarningText");
        _diagnostics.InfoBrush = theme.Brush("AccentText");
    }

    /// <summary>A document was attached (or its path/language changed).</summary>
    public void OnAttached()
    {
        EndSession();
        _diagnostics.Items = Doc?.Path is { } p ? Problems.ForFile(p) : [];
        if (Doc is { } d) LspManager.Track(d);
    }

    private void OnDiagnosticsChanged(string path)
    {
        if (Doc?.Path is { } p && string.Equals(Path.GetFullPath(p), path, StringComparison.OrdinalIgnoreCase))
            _diagnostics.Items = AppHost.Settings.ShowDiagnostics ? Problems.ForFile(p) : [];
    }

    // =====================================================================================
    // Typing

    private void OnTextEntering(object? sender, TextInputEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text) || Doc is null || !AppHost.Settings.AutoClosePairs || Doc.IsLarge) return;
        var c = e.Text;
        var caret = Area.Caret.Offset;

        // Typing the closing character that was inserted automatically just steps over it.
        if (_autoClosed is { IsDeleted: false } ac && ac.Offset == caret && caret < Text.TextLength && Text.GetText(caret, 1) == c)
        {
            Area.Caret.Offset = caret + 1;
            _autoClosed = null;
            e.Handled = true;
            return;
        }

        // Surround a selection with a pair.
        if (!Area.Selection.IsEmpty && !Area.Selection.IsMultiline && Pair(c) is { } pair && Area.Selection.SurroundingSegment is { } seg)
        {
            var inner = Text.GetText(seg);
            Text.Replace(seg.Offset, seg.Length, pair.Open + inner + pair.Close);
            Area.Selection = Selection.Create(Area, seg.Offset + pair.Open.Length, seg.Offset + pair.Open.Length + inner.Length);
            e.Handled = true;
        }
    }

    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (Doc is null || string.IsNullOrEmpty(e.Text)) return;
        var c = e.Text;
        var settings = AppHost.Settings;
        _owner.Document?.Touch();

        if (settings.AutoClosePairs && !Doc.IsLarge) AutoClose(c);

        // Signature help
        var client = LspManager.ClientFor(Doc);
        if (client is { SupportsSignatureHelp: true } && (client.SignatureTriggers.Contains(c) || c == ","))
            _ = ShowSignatureAsync();
        else if (c == ")") HideSignature();

        if (_completion is not null || !settings.AutoCompletion || Doc.IsLarge) return;
        var ch = c[^1];
        var isTrigger = client is not null && client.CompletionTriggers.Contains(c);
        var inClass = IsHtmlLike && CssClasses.PartialInClassAttribute(LineBeforeCaret()) is not null && (ch == ' ' || ch == '"' || ch == '\'');
        if (isTrigger || inClass)
        {
            _pendingTrigger = isTrigger ? c : null;
            _autoTimer.Stop();
            _autoTimer.Start();
        }
        else if (IsWordChar(ch) && WordBeforeCaret().Length >= 2)
        {
            _pendingTrigger = null;
            _autoTimer.Stop();
            _autoTimer.Start();
        }
    }

    private AutoPairInfo? Pair(string open) => Doc?.Language.AutoPairs.FirstOrDefault(p => p.Open == open && p.Open.Length == 1);

    private void AutoClose(string typed)
    {
        if (Pair(typed) is not { } pair) return;
        var caret = Area.Caret.Offset;
        var next = caret < Text.TextLength ? Text.GetCharAt(caret) : '\n';
        if (!(char.IsWhiteSpace(next) || ";:.,=}])>`".Contains(next))) return;
        if (pair.Open == pair.Close)
        {
            // Quotes: not after a word character (it's an apostrophe) and not when the quote count is odd before.
            var prev = caret >= 2 ? Text.GetCharAt(caret - 2) : ' ';
            if (char.IsLetterOrDigit(prev) || prev == pair.Open[0]) return;
        }

        Text.Insert(caret, pair.Close);
        Area.Caret.Offset = caret;
        _autoClosed = Text.CreateAnchor(caret);
        _autoClosed.MovementType = AnchorMovementType.AfterInsertion;
    }

    private void OnCaretChanged(object? sender, EventArgs e)
    {
        if (_session is not null && !_session.Contains(Area.Caret.Offset)) EndSession();
        if (_signature.IsOpen && Area.Caret.Line != _signatureLine) HideSignature();
        _hover.IsOpen = false;
    }

    // =====================================================================================
    // Keys

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (Doc is null) return;
        var mods = e.KeyModifiers;
        // The completion list handles its own keys (Enter, Tab, arrows, Escape).
        if (_completion is not null && e.Key is Key.Enter or Key.Tab or Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Escape) return;

        switch (e.Key)
        {
            case Key.Space when mods == KeyModifiers.Control:
                e.Handled = true;
                await ShowCompletionAsync(null, explicitRequest: true);
                break;
            case Key.Space when mods == (KeyModifiers.Control | KeyModifiers.Shift):
                e.Handled = true;
                await ShowSignatureAsync();
                break;
            case Key.F2 when mods == KeyModifiers.None && CanRename:
                e.Handled = true;
                if (TopLevel.GetTopLevel(_owner) is MainWindow rw) await rw.ViewModel.RenameSymbolCommand.ExecuteAsync(null);
                break;
            case Key.F12 when mods == KeyModifiers.Shift:
                e.Handled = true;
                if (TopLevel.GetTopLevel(_owner) is MainWindow fw) await fw.ViewModel.FindReferencesCommand.ExecuteAsync(null);
                break;
            case Key.F when mods == (KeyModifiers.Shift | KeyModifiers.Alt):
                e.Handled = true;
                if (TopLevel.GetTopLevel(_owner) is MainWindow mw) await mw.ViewModel.FormatDocumentCommand.ExecuteAsync(null);
                break;
            case Key.F12 when mods == KeyModifiers.None:
                e.Handled = true;
                await GoToDefinitionAsync(Area.Caret.Offset);
                break;
            case Key.Tab when mods == KeyModifiers.None:
                // In a snippet the current field is selected: Tab moves on instead of indenting.
                if (_session is not null && _session.Next(Area))
                {
                    if (_session.IsAtEnd) EndSession();
                    e.Handled = true;
                }
                else if (Area.Selection.IsEmpty && (TryExpandSnippetPrefix() || TryExpandEmmet()))
                {
                    e.Handled = true;
                }

                break;
            case Key.Tab when mods == KeyModifiers.Shift && _session is not null:
                _session.Previous(Area);
                e.Handled = true;
                break;
            case Key.Escape:
                if (_session is not null || _signature.IsOpen || _hover.IsOpen)
                {
                    EndSession();
                    HideSignature();
                    _hover.IsOpen = false;
                }

                break;
            case Key.Back when mods == KeyModifiers.None && Area.Selection.IsEmpty && AppHost.Settings.AutoClosePairs:
                var caret = Area.Caret.Offset;
                if (caret > 0 && caret < Text.TextLength && Pair(Text.GetText(caret - 1, 1)) is { } p && Text.GetText(caret, 1) == p.Close)
                {
                    Text.Remove(caret - 1, 2);
                    e.Handled = true;
                }

                break;
        }
    }

    // =====================================================================================
    // Completion

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '$' or '-' or '@';

    private string LineBeforeCaret()
    {
        var line = Text.GetLineByOffset(Area.Caret.Offset);
        return Text.GetText(line.Offset, Area.Caret.Offset - line.Offset);
    }

    /// <summary>Identifier left of the caret ("-" only counts in CSS-ish contexts).</summary>
    private string WordBeforeCaret()
    {
        var before = LineBeforeCaret();
        var dash = LanguageId is "css" or "scss" or "less" || IsHtmlLike;
        var i = before.Length;
        while (i > 0 && (char.IsLetterOrDigit(before[i - 1]) || before[i - 1] is '_' or '$' || dash && before[i - 1] == '-')) i--;
        return before[i..];
    }

    public async Task ShowCompletionAsync(string? trigger, bool explicitRequest)
    {
        if (Gone || Doc is not { } doc || _completion is not null) return;
        _requestCts?.Cancel();
        var cts = _requestCts = new CancellationTokenSource();
        var caret = Area.Caret.Offset;
        var line = LineBeforeCaret();
        var classPartial = IsHtmlLike ? CssClasses.PartialInClassAttribute(line) : null;
        var prefix = classPartial ?? WordBeforeCaret();
        var start = caret - prefix.Length;
        var items = new List<CompletionItem>();

        // CSS classes inside class="…"
        if (classPartial is not null)
        {
            var root = WorkspaceRoot();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            // Thousands of classes (Bootstrap, Tailwind): once a letter is typed only names containing it go into the list,
            // so the window opens instantly (backspacing to an empty prefix closes it anyway).
            bool Keep(string n) => classPartial.Length == 0 || n.Contains(classPartial[0], StringComparison.OrdinalIgnoreCase);
            foreach (var n in CssClassIndex.ForWorkspace(root))
                if (Keep(n) && seen.Add(n)) items.Add(new CompletionItem(this, n, n, CompletionSource.CssClass, "hash", Loc.T("Assist.ProjectClass"), priority: 2));
            foreach (var n in CssClassIndex.Bootstrap)
                if (Keep(n) && seen.Add(n)) items.Add(new CompletionItem(this, n, n, CompletionSource.CssClass, "hash", "Bootstrap", priority: 1));
        }
        else
        {
            // Snippets
            foreach (var s in SnippetStore.For(LanguageId))
                items.Add(new CompletionItem(this, s.Prefix, s.Body, CompletionSource.Snippet, "wand-sparkles", s.Name, s.Description, isSnippet: true, priority: 1));

            // Language server
            var client = LspManager.ClientFor(doc);
            if (client is not null && doc.Path is { } path)
            {
                try
                {
                    await LspManager.FlushAsync(doc);
                    if (Gone) return;
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(explicitRequest ? 5 : 2));
                    var loc = Text.GetLocation(caret);
                    var result = await client.CompletionAsync(path, new LspPosition(loc.Line - 1, loc.Column - 1), trigger, timeout.Token);
                    if (cts.IsCancellationRequested || Gone || Area.Caret.Offset < start) return;
                    var rank = 0;
                    foreach (var r in result.OrderBy(r => r.SortText, StringComparer.Ordinal).Take(400))
                    {
                        (int, int)? range = r.EditRange is { } er ? DiagnosticRenderer.Span(Text, er) : null;
                        items.Add(new CompletionItem(this, r.Label, r.InsertText, CompletionSource.Server, CompletionItem.IconForKind(r.Kind), r.Detail, r.Documentation,
                            r.IsSnippet, priority: 3 - rank++ * 0.001, filterText: r.FilterText, range: range));
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or LspException or IOException or ObjectDisposedException)
                {
                    if (cts.IsCancellationRequested) return;
                }
            }

            // Words of the document
            if (AppHost.Settings.WordCompletion && prefix.Length > 0)
            {
                var known = new HashSet<string>(items.Select(i => i.Label), StringComparer.Ordinal);
                foreach (var w in DocumentWords(caret, prefix))
                    if (known.Add(w)) items.Add(new CompletionItem(this, w, w, CompletionSource.Word, "type", priority: 0));
            }
        }

        if (cts.IsCancellationRequested || Gone || items.Count == 0 || _completion is not null) return;
        // Typing went on while the server answered: the prefix is what is in front of the caret now.
        caret = Area.Caret.Offset;
        if (caret < start) return;
        var typed = Text.GetText(start, caret - start);
        if (!explicitRequest && trigger is null && classPartial is null && !items.Any(i => i.Text.StartsWith(typed, StringComparison.OrdinalIgnoreCase)))
            return;

        var window = new CompletionWindow(Area)
        {
            StartOffset = start,
            EndOffset = caret,
            CloseWhenCaretAtBeginning = !explicitRequest && classPartial is null,
            MinWidth = 300
        };
        if (window.Child is Control child) child.MinWidth = 300;
        foreach (var item in items) window.CompletionList.CompletionData.Add(item);
        window.Closed += (_, _) =>
        {
            if (_completion == window) _completion = null;
        };
        _completion = window;
        window.Show();
        if (typed.Length > 0) window.CompletionList.SelectItem(typed);
    }

    /// <summary>Distinct identifiers of the document starting with the prefix (only around the caret in big files).</summary>
    private IEnumerable<string> DocumentWords(int caret, string prefix)
    {
        var doc = Text;
        int from = 0, to = doc.TextLength;
        if (doc.TextLength > 1_000_000)
        {
            var line = doc.GetLineByOffset(caret).LineNumber;
            from = doc.GetLineByNumber(Math.Max(1, line - 3000)).Offset;
            to = doc.GetLineByNumber(Math.Min(doc.LineCount, line + 3000)).EndOffset;
        }

        var text = doc.GetText(from, to - from);
        var found = new HashSet<string>(StringComparer.Ordinal);
        var i = 0;
        while (i < text.Length && found.Count < 500)
        {
            if (!(char.IsLetter(text[i]) || text[i] == '_'))
            {
                i++;
                continue;
            }

            var s = i;
            while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
            var len = i - s;
            if (len > prefix.Length && len >= 3 && len < 64 && from + s + len != caret &&
                string.Compare(text, s, prefix, 0, prefix.Length, StringComparison.OrdinalIgnoreCase) == 0)
                found.Add(text.Substring(s, len));
        }

        return found;
    }

    /// <summary>Inserts a chosen completion: plain text, a snippet with tab stops, or a server edit range.</summary>
    internal void Accept(CompletionItem item, ISegment segment)
    {
        var start = segment.Offset;
        var end = segment.EndOffset;
        if (item.Range is { } r)
        {
            start = Math.Min(r.Start, start);
            end = Math.Max(end, Area.Caret.Offset);
        }

        if (item.Source == CompletionSource.CssClass)
        {
            Text.Replace(start, end - start, item.Insert);
            return;
        }

        if (item.IsSnippet) InsertSnippet(start, end - start, item.Insert);
        else Text.Replace(start, end - start, item.Insert);
    }

    // =====================================================================================
    // Snippets and Emmet

    private (string Indent, string Unit, string NewLine) Formatting(int offset)
    {
        var line = Text.GetLineByOffset(offset);
        var lineText = Text.GetText(line.Offset, line.Length);
        var indent = lineText[..(lineText.Length - lineText.TrimStart(' ', '\t').Length)];
        var s = AppHost.Settings;
        var unit = s.InsertSpaces ? new string(' ', s.TabSize) : "\t";
        var nl = Doc is { } d ? LineEndings.Text(d.LineEnding) : "\n";
        return (indent, unit, nl);
    }

    /// <summary>Replaces a range with an expanded snippet and starts tab-stop navigation.</summary>
    public void InsertSnippet(int offset, int length, string body)
    {
        var (indent, unit, nl) = Formatting(offset);
        var selected = Area.Selection.IsEmpty ? null : Area.Selection.GetText();
        var expansion = Snippets.Expand(body, Snippets.Variables(Doc?.Path, selected, WorkspaceRoot()), indent, unit, nl);
        Text.BeginUpdate();
        try
        {
            Text.Replace(offset, length, expansion.Text);
        }
        finally
        {
            Text.EndUpdate();
        }

        EndSession();
        var real = expansion.Stops.Where(s => s.Index > 0).ToList();
        if (real.Count == 0)
        {
            Area.Caret.Offset = offset + expansion.Stops[^1].Offset;
            return;
        }

        _session = new SnippetSession(Text, offset, expansion);
        _session.Select(Area, 0);
    }

    private bool TryExpandSnippetPrefix()
    {
        if (Doc is null) return false;
        var word = WordBeforeCaret();
        if (word.Length == 0) return false;
        var snippet = SnippetStore.For(LanguageId).FirstOrDefault(s => s.Prefix == word);
        if (snippet is null) return false;
        InsertSnippet(Area.Caret.Offset - word.Length, word.Length, snippet.Body);
        return true;
    }

    private bool TryExpandEmmet()
    {
        if (!AppHost.Settings.Emmet || !IsHtmlLike || Doc is null) return false;
        var before = LineBeforeCaret();
        var abbr = Emmet.AbbreviationBefore(before, before.Length);
        if (abbr is null || !Emmet.LooksLikeAbbreviation(abbr)) return false;
        // Not inside a tag or attribute: the character before the abbreviation must not be inside "<…".
        var head = before[..^abbr.Length];
        if (head.LastIndexOf('<') > head.LastIndexOf('>')) return false;
        var (indent, unit, nl) = Formatting(Area.Caret.Offset);
        var result = Emmet.Expand(abbr, unit, indent, nl);
        if (result is null) return false;
        var start = Area.Caret.Offset - abbr.Length;
        Text.Replace(start, abbr.Length, result.Text);
        Area.Caret.Offset = start + result.Caret;
        return true;
    }

    private void EndSession()
    {
        _session?.Dispose();
        _session = null;
    }

    // =====================================================================================
    // Signature help

    private async Task ShowSignatureAsync()
    {
        if (Doc is not { Path: { } path } doc || LspManager.ClientFor(doc) is not { SupportsSignatureHelp: true } client) return;
        try
        {
            await LspManager.FlushAsync(doc);
            if (Gone) return;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var loc = Text.GetLocation(Area.Caret.Offset);
            var sig = await client.SignatureHelpAsync(path, new LspPosition(loc.Line - 1, loc.Column - 1), timeout.Token);
            if (Gone) return;
            if (sig is null)
            {
                HideSignature();
                return;
            }

            var text = new TextBlock { FontFamily = _editor.FontFamily, FontSize = Math.Max(11, _editor.FontSize - 1), TextWrapping = TextWrapping.Wrap, MaxWidth = 640 };
            var a = Math.Clamp(sig.ActiveStart, 0, sig.Label.Length);
            var len = Math.Clamp(sig.ActiveLength, 0, sig.Label.Length - a);
            text.Inlines = new InlineCollection
            {
                new Run(sig.Label[..a]),
                new Run(sig.Label.Substring(a, len)) { FontWeight = FontWeight.Bold, Foreground = AppHost.Theme.Brush("AccentText") },
                new Run(sig.Label[(a + len)..])
            };
            var panel = new StackPanel { Spacing = 6, Children = { text } };
            if (!string.IsNullOrWhiteSpace(sig.Documentation))
                panel.Children.Add(new TextBlock { Text = Trim(sig.Documentation, 600), TextWrapping = TextWrapping.Wrap, MaxWidth = 640, FontSize = 12, Foreground = AppHost.Theme.Brush("TextSecondary") });
            _signature.Child = Card(panel);
            var pos = Area.TextView.GetVisualPosition(Area.Caret.Position, AvaloniaEdit.Rendering.VisualYPosition.LineTop) - Area.TextView.ScrollOffset;
            _signature.PlacementRect = new Rect(pos.X, pos.Y - 2, 1, 1);
            _signatureLine = Area.Caret.Line;
            _signature.IsOpen = true;
        }
        catch (Exception ex) when (ex is OperationCanceledException or LspException or IOException or ObjectDisposedException)
        {
        }
    }

    private void HideSignature()
    {
        _signature.IsOpen = false;
        _signatureLine = -1;
    }

    // =====================================================================================
    // Hover

    private async void OnPointerHover(object? sender, PointerEventArgs e)
    {
        if (Gone || Doc is not { } doc || _completion is not null) return;
        var view = Area.TextView;
        var pos = view.GetPositionFloor(e.GetPosition(view) + view.ScrollOffset);
        if (pos is null) return;
        var offset = Text.GetOffset(pos.Value.Location);
        _hoverCts?.Cancel();
        var cts = _hoverCts = new CancellationTokenSource();

        var panel = new StackPanel { Spacing = 8, MaxWidth = 560 };
        foreach (var d in _diagnostics.At(Text, offset).Take(4))
        {
            var icon = d.Severity switch
            {
                DiagnosticSeverity.Error => ("circle-x", "DangerText"),
                DiagnosticSeverity.Warning => ("triangle-alert", "WarningText"),
                _ => ("info", "AccentText")
            };
            panel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    new Controls.LineIcon { Icon = icon.Item1, Size = 14, Foreground = AppHost.Theme.Brush(icon.Item2), VerticalAlignment = VerticalAlignment.Top },
                    new TextBlock { Text = Trim(d.Message, 800) + (d.Source is null ? "" : $"  ({d.Source})"), TextWrapping = TextWrapping.Wrap, MaxWidth = 520 }
                }
            });
        }

        if (ImageAt(offset) is { } image)
        {
            try
            {
                await using var stream = File.OpenRead(image);
                var bitmap = Bitmap.DecodeToWidth(stream, 240);
                panel.Children.Add(new Image { Source = bitmap, MaxWidth = 240, MaxHeight = 240, HorizontalAlignment = HorizontalAlignment.Left });
                panel.Children.Add(new TextBlock { Text = $"{Path.GetFileName(image)} · {bitmap.PixelSize.Width}×{bitmap.PixelSize.Height}", FontSize = 11.5, Foreground = AppHost.Theme.Brush("TextSecondary") });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
            {
            }
        }

        if (cts.IsCancellationRequested || Gone) return;
        if (LspManager.ClientFor(doc) is { SupportsHover: true } client && doc.Path is { } path)
        {
            try
            {
                await LspManager.FlushAsync(doc);
                if (Gone) return;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                var loc = Text.GetLocation(offset);
                var info = await client.HoverAsync(path, new LspPosition(loc.Line - 1, loc.Column - 1), timeout.Token);
                if (!string.IsNullOrWhiteSpace(info))
                    panel.Children.Add(new SelectableTextBlock { Text = Trim(info, 1500), TextWrapping = TextWrapping.Wrap, FontFamily = _editor.FontFamily, FontSize = Math.Max(11, _editor.FontSize - 1.5), MaxWidth = 560 });
            }
            catch (Exception ex) when (ex is OperationCanceledException or LspException or IOException or ObjectDisposedException)
            {
            }
        }

        if (cts.IsCancellationRequested || Gone || panel.Children.Count == 0) return;
        _hover.Child = Card(panel);
        _hover.IsOpen = true;
    }

    private void OnPointerHoverStopped(object? sender, PointerEventArgs e)
    {
        _hoverCts?.Cancel();
        _hover.IsOpen = false;
    }

    private static Border Card(Control content) => new()
    {
        Background = AppHost.Theme.Brush("SurfaceCard"),
        BorderBrush = AppHost.Theme.Brush("Border"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(10, 8),
        Child = content
    };

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    // =====================================================================================
    // Paths in strings: image preview and Ctrl+click

    /// <summary>The quoted or url()-wrapped text around an offset, e.g. img/logo.png in src="img/logo.png".</summary>
    private string? PathTextAt(int offset)
    {
        var line = Text.GetLineByOffset(offset);
        var text = Text.GetText(line.Offset, line.Length);
        var i = offset - line.Offset;
        if (i < 0 || i > text.Length) return null;
        static bool Stop(char c) => c is '"' or '\'' or '(' or ')' or '`' or '<' or '>' || char.IsWhiteSpace(c);
        var s = i;
        while (s > 0 && !Stop(text[s - 1])) s--;
        var e = i;
        while (e < text.Length && !Stop(text[e])) e++;
        if (e <= s) return null;
        var value = text[s..e].Split('?', '#')[0];
        return value.Length is > 0 and < 260 ? value : null;
    }

    private string? ResolvePath(string value)
    {
        try
        {
            if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
            if (value.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
            {
                var godot = Doc?.Path is { } dp ? FindUp(Path.GetDirectoryName(dp), "project.godot") : null;
                return godot is null ? null : Existing(Path.Combine(godot, value[6..]));
            }

            value = Uri.UnescapeDataString(value).Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(value) && File.Exists(value)) return value;
            var candidates = new List<string>();
            if (Doc?.Path is { } p) candidates.Add(Path.GetDirectoryName(p)!);
            if (WorkspaceRoot() is { } root) candidates.Add(root);
            foreach (var dir in candidates)
            {
                var full = Path.GetFullPath(Path.Combine(dir, value.TrimStart(Path.DirectorySeparatorChar)));
                if (File.Exists(full)) return full;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UriFormatException)
        {
        }

        return null;
    }

    private static string? Existing(string p) => File.Exists(p) ? Path.GetFullPath(p) : null;

    private static string? FindUp(string? dir, string marker)
    {
        for (; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            if (File.Exists(Path.Combine(dir, marker))) return dir;
        }

        return null;
    }

    private string? ImageAt(int offset)
    {
        if (PathTextAt(offset) is not { } value || !ImageExtensions.Contains(Path.GetExtension(value))) return null;
        return ResolvePath(value);
    }

    private string? WorkspaceRoot() =>
        TopLevel.GetTopLevel(_owner) is MainWindow w ? w.ViewModel.Explorer.RootPath : null;

    // =====================================================================================
    // Go to definition

    private async void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control || !e.GetCurrentPoint(Area.TextView).Properties.IsLeftButtonPressed) return;
        var view = Area.TextView;
        var pos = view.GetPositionFloor(e.GetPosition(view) + view.ScrollOffset);
        if (pos is null) return;
        e.Handled = true;
        await GoToDefinitionAsync(Text.GetOffset(pos.Value.Location));
    }

    public async Task GoToDefinitionAsync(int offset)
    {
        if (Doc is not { } doc || TopLevel.GetTopLevel(_owner) is not MainWindow window) return;

        // A file path in a string (href, src, import, res://) opens that file.
        if (PathTextAt(offset) is { } value && ResolvePath(value) is { } file)
        {
            await window.ViewModel.OpenAtLineAsync(file, 1, 1);
            return;
        }

        if (LspManager.ClientFor(doc) is not { SupportsDefinition: true } client || doc.Path is not { } path) return;
        try
        {
            await LspManager.FlushAsync(doc);
            if (Gone) return;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var loc = Text.GetLocation(offset);
            var targets = await client.DefinitionAsync(path, new LspPosition(loc.Line - 1, loc.Column - 1), timeout.Token);
            if (_disposed) return;
            if (targets.FirstOrDefault() is { } t && File.Exists(t.Path))
                await window.ViewModel.OpenAtLineAsync(t.Path, t.Range.Start.Line + 1, t.Range.Start.Character + 1);
        }
        catch (Exception ex) when (ex is OperationCanceledException or LspException or IOException or ObjectDisposedException)
        {
        }
    }

    // =====================================================================================
    // Formatting, rename, references, symbols

    private int OffsetOf(LspPosition p)
    {
        var line = Math.Clamp(p.Line + 1, 1, Text.LineCount);
        var dl = Text.GetLineByNumber(line);
        return dl.Offset + Math.Clamp(p.Character, 0, dl.Length);
    }

    /// <summary>Position of the caret for server requests.</summary>
    public LspPosition CaretPosition()
    {
        var loc = Text.GetLocation(Area.Caret.Offset);
        return new LspPosition(loc.Line - 1, loc.Column - 1);
    }

    /// <summary>Applies server edits to this editor's document as one undo step (back to front).</summary>
    public void ApplyEdits(IEnumerable<LspTextEdit> edits)
    {
        var list = edits.Select(e => (Start: OffsetOf(e.Range.Start), End: OffsetOf(e.Range.End), e.NewText))
            .OrderByDescending(e => e.Start).ThenByDescending(e => e.End).ToList();
        if (list.Count == 0) return;
        Text.BeginUpdate();
        try
        {
            foreach (var (start, end, newText) in list) Text.Replace(start, Math.Max(0, end - start), newText);
        }
        finally
        {
            Text.EndUpdate();
        }
    }

    /// <summary>Format document (Shift+Alt+F): false when no server can format this language.</summary>
    public async Task<bool> FormatAsync()
    {
        if (Doc is not { Path: { } path } doc || LspManager.ClientFor(doc) is not { SupportsFormatting: true } client) return false;
        try
        {
            await LspManager.FlushAsync(doc);
            if (Gone) return false;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var s = AppHost.Settings;
            var version = Text.Version;
            var edits = await client.FormattingAsync(path, s.TabSize, s.InsertSpaces, timeout.Token);
            // Typed while the server formatted: its positions no longer fit – better no formatting than a broken file.
            if (Gone) return true;
            if (!ReferenceEquals(version, Text.Version)) return true;
            ApplyEdits(edits);
            return true;
        }
        catch (Exception ex) when (ex is OperationCanceledException or LspException or IOException or ObjectDisposedException)
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<LspLocation>> ReferencesAsync()
    {
        if (Doc is not { Path: { } path } doc || LspManager.ClientFor(doc) is not { SupportsReferences: true } client) return [];
        try
        {
            await LspManager.FlushAsync(doc);
            if (Gone) return [];
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return await client.ReferencesAsync(path, CaretPosition(), timeout.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or LspException or IOException or ObjectDisposedException)
        {
            return [];
        }
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<LspTextEdit>>?> RenameAsync(string newName)
    {
        if (Doc is not { Path: { } path } doc || LspManager.ClientFor(doc) is not { SupportsRename: true } client) return null;
        try
        {
            await LspManager.FlushAsync(doc);
            if (Gone) return null;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            return await client.RenameAsync(path, CaretPosition(), newName, timeout.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or LspException or IOException or ObjectDisposedException)
        {
            return null;
        }
    }

    public bool CanRename => Doc is { } d && LspManager.ClientFor(d) is { SupportsRename: true };

    /// <summary>Word at the caret (rename dialog default).</summary>
    public string WordAtCaret()
    {
        var line = Text.GetLineByOffset(Area.Caret.Offset);
        var t = Text.GetText(line.Offset, line.Length);
        var i = Area.Caret.Offset - line.Offset;
        var s = i;
        while (s > 0 && (char.IsLetterOrDigit(t[s - 1]) || t[s - 1] == '_')) s--;
        var e = i;
        while (e < t.Length && (char.IsLetterOrDigit(t[e]) || t[e] == '_')) e++;
        return t[s..e];
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^\s*(?:export\s+|public\s+|private\s+|protected\s+|internal\s+|static\s+|async\s+|abstract\s+|sealed\s+|partial\s+|override\s+|virtual\s+)*(?:function\s+|class\s+|interface\s+|enum\s+|struct\s+|record\s+|def\s+|func\s+|fn\s+|sub\s+|signal\s+|const\s+(?=\w+\s*=\s*(?:async\s*)?\())([A-Za-z_$][\w$]*)", System.Text.RegularExpressions.RegexOptions.Multiline)]
    private static partial System.Text.RegularExpressions.Regex SymbolPattern();

    /// <summary>Symbols of the document: from the language server, otherwise found by a simple pattern (function, class, def, func …).</summary>
    public async Task<IReadOnlyList<LspSymbol>> SymbolsAsync()
    {
        if (Doc is { Path: { } path } doc && LspManager.ClientFor(doc) is { SupportsSymbols: true } client)
        {
            try
            {
                await LspManager.FlushAsync(doc);
                if (Gone) return [];
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var list = await client.DocumentSymbolsAsync(path, timeout.Token);
                if (Gone) return [];
                if (list.Count > 0) return list;
            }
            catch (Exception ex) when (ex is OperationCanceledException or LspException or IOException or ObjectDisposedException)
            {
            }
        }

        if (Text.TextLength > 5_000_000) return [];
        var text = Text.Text;
        var result = new List<LspSymbol>();
        foreach (System.Text.RegularExpressions.Match m in SymbolPattern().Matches(text))
        {
            var g = m.Groups[1];
            var loc = Text.GetLocation(g.Index);
            var pos = new LspPosition(loc.Line - 1, loc.Column - 1);
            result.Add(new LspSymbol(g.Value, 12, null, new LspRange(pos, pos), 0));
        }

        return result;
    }

    public void Dispose()
    {
        _disposed = true;
        _autoTimer.Stop();
        _requestCts?.Cancel();
        _hoverCts?.Cancel();
        _completion?.Hide();
        _completion = null;
        EndSession();
        var area = _editor.TextArea;
        area.TextEntering -= OnTextEntering;
        area.TextEntered -= OnTextEntered;
        area.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        area.TextView.PointerHover -= OnPointerHover;
        area.TextView.PointerHoverStopped -= OnPointerHoverStopped;
        area.TextView.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
        area.Caret.PositionChanged -= OnCaretChanged;
        area.TextView.BackgroundRenderers.Remove(_diagnostics);
        Problems.FileChanged -= OnDiagnosticsChanged;
        _hover.IsOpen = false;
        _signature.IsOpen = false;
    }
}

/// <summary>Tab-stop navigation of an inserted snippet; mirrors repeat what is typed into their first stop.</summary>
internal sealed class SnippetSession : IDisposable
{
    private readonly TextDocument _doc;
    private readonly List<(int Index, TextAnchor Start, TextAnchor End)> _stops = [];
    private readonly List<(int Index, TextAnchor Start, TextAnchor End)> _mirrors = [];
    private readonly TextAnchor _regionStart;
    private readonly TextAnchor _regionEnd;
    private int _current;
    private bool _syncing;

    public SnippetSession(TextDocument doc, int offset, SnippetExpansion expansion)
    {
        _doc = doc;
        foreach (var s in expansion.Stops) _stops.Add((s.Index, Anchor(offset + s.Offset, false), Anchor(offset + s.Offset + s.Length, true)));
        foreach (var m in expansion.Mirrors) _mirrors.Add((m.Index, Anchor(offset + m.Offset, false), Anchor(offset + m.Offset + m.Length, true)));
        _regionStart = Anchor(offset, false);
        _regionEnd = Anchor(offset + expansion.Text.Length, true);
        if (_mirrors.Count > 0) _doc.TextChanged += OnTextChanged;
    }

    private TextAnchor Anchor(int offset, bool after)
    {
        var a = _doc.CreateAnchor(Math.Clamp(offset, 0, _doc.TextLength));
        a.MovementType = after ? AnchorMovementType.AfterInsertion : AnchorMovementType.BeforeInsertion;
        a.SurviveDeletion = true;
        return a;
    }

    public bool IsAtEnd => _current >= _stops.Count - 1;

    public bool Contains(int offset) => offset >= _regionStart.Offset && offset <= _regionEnd.Offset;

    public void Select(TextArea area, int index)
    {
        _current = Math.Clamp(index, 0, _stops.Count - 1);
        var (_, start, end) = _stops[_current];
        area.Caret.Offset = end.Offset;
        area.Selection = end.Offset > start.Offset ? Selection.Create(area, start.Offset, end.Offset) : Selection.Create(area, start.Offset, start.Offset);
        area.Caret.Offset = end.Offset;
        area.Caret.BringCaretToView();
    }

    public bool Next(TextArea area)
    {
        if (_current >= _stops.Count - 1) return false;
        Select(area, _current + 1);
        return true;
    }

    public void Previous(TextArea area) => Select(area, Math.Max(0, _current - 1));

    private void OnTextChanged(object? sender, EventArgs e)
    {
        if (_syncing) return;
        var (index, start, end) = _stops[_current];
        if (index <= 0) return;
        var value = _doc.GetText(start.Offset, Math.Max(0, end.Offset - start.Offset));
        var targets = _mirrors.Where(m => m.Index == index && _doc.GetText(m.Start.Offset, Math.Max(0, m.End.Offset - m.Start.Offset)) != value).ToList();
        if (targets.Count == 0) return;
        // Not inside the change notification: update right after it, as part of the same undo step.
        Dispatcher.UIThread.Post(() =>
        {
            _syncing = true;
            try
            {
                _doc.UndoStack.StartContinuedUndoGroup();
                foreach (var (_, ms, me) in targets)
                {
                    if (ms.IsDeleted || me.IsDeleted) continue;
                    _doc.Replace(ms.Offset, Math.Max(0, me.Offset - ms.Offset), value);
                }
            }
            finally
            {
                _doc.UndoStack.EndUndoGroup();
                _syncing = false;
            }
        });
    }

    public void Dispose() => _doc.TextChanged -= OnTextChanged;
}
