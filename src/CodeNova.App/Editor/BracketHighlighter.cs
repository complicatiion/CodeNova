using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace CodeNova.App.Editor;

/// <summary>Highlights the bracket at the caret and its partner ((), [], {}); scans at most 50 000 characters.</summary>
public sealed class BracketHighlighter : IBackgroundRenderer
{
    private const int MaxScan = 50_000;
    private const string Open = "([{";
    private const string Close = ")]}";
    private readonly TextEditor _editor;
    private (int A, int B)? _pair;

    public BracketHighlighter(TextEditor editor) => _editor = editor;

    public IBrush? Brush { get; set; }

    public bool Enabled { get; set; } = true;

    public KnownLayer Layer => KnownLayer.Selection;

    public void Update()
    {
        var old = _pair;
        _pair = Enabled ? Find() : null;
        if (old != _pair) _editor.TextArea.TextView.InvalidateLayer(Layer);
    }

    private (int, int)? Find()
    {
        var doc = _editor.Document;
        if (doc is null || doc.TextLength == 0) return null;
        var caret = _editor.TextArea.Caret.Offset;
        // Bracket right after the caret first, then the one before it.
        foreach (var pos in new[] { caret, caret - 1 })
        {
            if (pos < 0 || pos >= doc.TextLength) continue;
            var ch = doc.GetCharAt(pos);
            var open = Open.IndexOf(ch);
            if (open >= 0 && Scan(doc, pos, Open[open], Close[open], 1) is { } close) return (pos, close);
            var closeIdx = Close.IndexOf(ch);
            if (closeIdx >= 0 && Scan(doc, pos, Close[closeIdx], Open[closeIdx], -1) is { } partner) return (partner, pos);
        }

        return null;
    }

    private static int? Scan(TextDocument doc, int from, char self, char partner, int dir)
    {
        var depth = 0;
        var limit = Math.Min(MaxScan, dir > 0 ? doc.TextLength - from : from + 1);
        for (int i = from, n = 0; n < limit; i += dir, n++)
        {
            var c = doc.GetCharAt(i);
            if (c == self) depth++;
            else if (c == partner && --depth == 0) return i;
        }

        return null;
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_pair is not { } pair || Brush is null || _editor.Document is null) return;
        var builder = new BackgroundGeometryBuilder { CornerRadius = 2 };
        builder.AddSegment(textView, new TextSegment { StartOffset = pair.A, Length = 1 });
        builder.AddSegment(textView, new TextSegment { StartOffset = pair.B, Length = 1 });
        if (builder.CreateGeometry() is { } geometry) drawingContext.DrawGeometry(Brush, null, geometry);
    }
}
