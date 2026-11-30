using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using CodeNova.Core.Lsp;

namespace CodeNova.App.Editor;

/// <summary>Squiggly underlines for language server diagnostics (errors red, warnings amber, hints dotted).</summary>
public sealed class DiagnosticRenderer : IBackgroundRenderer
{
    private readonly TextView _view;
    private IReadOnlyList<LspDiagnostic> _items = [];

    public DiagnosticRenderer(TextView view) => _view = view;

    public KnownLayer Layer => KnownLayer.Selection;

    public IBrush ErrorBrush { get; set; } = Brushes.IndianRed;
    public IBrush WarningBrush { get; set; } = Brushes.Goldenrod;
    public IBrush InfoBrush { get; set; } = Brushes.SteelBlue;

    public IReadOnlyList<LspDiagnostic> Items
    {
        get => _items;
        set
        {
            _items = value;
            _view.InvalidateLayer(Layer);
        }
    }

    /// <summary>Offset range of a diagnostic in the current document (clamped; empty ranges cover one character).</summary>
    public static (int Start, int End) Span(TextDocument doc, LspRange r)
    {
        static int Offset(TextDocument d, LspPosition p)
        {
            var line = Math.Clamp(p.Line + 1, 1, d.LineCount);
            var dl = d.GetLineByNumber(line);
            return dl.Offset + Math.Clamp(p.Character, 0, dl.Length);
        }

        var start = Offset(doc, r.Start);
        var end = Offset(doc, r.End);
        if (end <= start)
        {
            var line = doc.GetLineByOffset(start);
            end = Math.Min(line.EndOffset, start + 1);
            if (end <= start && start > line.Offset) start--;
        }

        return (start, Math.Max(start, end));
    }

    /// <summary>Diagnostics at a document offset (hover tooltip).</summary>
    public IEnumerable<LspDiagnostic> At(TextDocument doc, int offset) =>
        _items.Where(d =>
        {
            var (s, e) = Span(doc, d.Range);
            return offset >= s && offset <= e;
        });

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_items.Count == 0 || textView.Document is not { } doc || !textView.VisualLinesValid) return;
        var visible = textView.VisualLines;
        if (visible.Count == 0) return;
        var firstOffset = visible[0].FirstDocumentLine.Offset;
        var lastOffset = visible[^1].LastDocumentLine.EndOffset;

        foreach (var d in _items)
        {
            var (start, end) = Span(doc, d.Range);
            if (end < firstOffset || start > lastOffset) continue;
            var brush = d.Severity switch
            {
                DiagnosticSeverity.Error => ErrorBrush,
                DiagnosticSeverity.Warning => WarningBrush,
                _ => InfoBrush
            };
            var pen = new Pen(brush, 1.2);
            var segment = new TextSegment { StartOffset = start, EndOffset = end };
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
            {
                var y = rect.Bottom - 1.5;
                if (d.Severity is DiagnosticSeverity.Hint)
                {
                    for (var x = rect.Left; x < rect.Right; x += 3) drawingContext.DrawRectangle(brush, null, new Rect(x, y, 1, 1));
                    continue;
                }

                var geometry = new StreamGeometry();
                using (var ctx = geometry.Open())
                {
                    const double step = 2.5;
                    ctx.BeginFigure(new Point(rect.Left, y), false);
                    var up = true;
                    for (var x = rect.Left + step; x <= rect.Right + 0.01; x += step)
                    {
                        ctx.LineTo(new Point(x, up ? y - 2 : y));
                        up = !up;
                    }

                    ctx.EndFigure(false);
                }

                drawingContext.DrawGeometry(null, pen, geometry);
            }
        }
    }
}
