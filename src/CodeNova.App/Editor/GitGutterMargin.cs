using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using CodeNova.Core.Git;

namespace CodeNova.App.Editor;

/// <summary>Thin bar left of the text: added (green), modified (blue), deleted (red marker) lines against Git HEAD.</summary>
public sealed class GitGutterMargin : AbstractMargin
{
    private IReadOnlyList<LineChange> _changes = [];

    public IBrush AddedBrush { get; set; } = new SolidColorBrush(Color.Parse("#3FB950"));
    public IBrush ModifiedBrush { get; set; } = new SolidColorBrush(Color.Parse("#4C9AFF"));
    public IBrush DeletedBrush { get; set; } = new SolidColorBrush(Color.Parse("#F85149"));

    public IReadOnlyList<LineChange> Changes
    {
        get => _changes;
        set
        {
            _changes = value;
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(4, 0);

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView is not null) oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView is not null) newTextView.VisualLinesChanged += OnVisualLinesChanged;
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        if (_changes.Count == 0 || TextView is not { VisualLinesValid: true } view) return;
        foreach (var line in view.VisualLines)
        {
            var number = line.FirstDocumentLine.LineNumber;
            var top = line.VisualTop - view.VerticalOffset;
            foreach (var c in _changes)
            {
                if (c.Kind == LineChangeKind.Deleted)
                {
                    if (c.Line != number) continue;
                    // Small wedge at the top of the line after the removed lines.
                    var g = new StreamGeometry();
                    using (var ctx = g.Open())
                    {
                        ctx.BeginFigure(new Point(0, top - 3), true);
                        ctx.LineTo(new Point(4, top));
                        ctx.LineTo(new Point(0, top + 3));
                        ctx.EndFigure(true);
                    }

                    context.DrawGeometry(DeletedBrush, null, g);
                }
                else if (number >= c.Line && number < c.Line + c.Count)
                {
                    context.FillRectangle(c.Kind == LineChangeKind.Added ? AddedBrush : ModifiedBrush, new Rect(0, top, 3, line.Height));
                }
            }
        }
    }
}

/// <summary>
/// Marks on the vertical scroll bar: errors, warnings, Git changes and the caret line, drawn over the whole length of
/// the document. Pure drawing on top of the scroll bar (no hit testing), so it costs nothing while scrolling.
/// </summary>
public sealed class OverviewRuler : Avalonia.Controls.Control
{
    public int LineCount { get; set; } = 1;
    public int CaretLine { get; set; }
    public IReadOnlyList<(int Line, IBrush Brush)> Marks { get; set; } = [];
    public IBrush CaretBrush { get; set; } = Brushes.White;

    public OverviewRuler()
    {
        IsHitTestVisible = false;
        Width = 10;
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
    }

    public override void Render(DrawingContext context)
    {
        var h = Bounds.Height;
        if (h <= 0 || LineCount <= 0) return;
        double Y(int line) => Math.Clamp((line - 1) / (double)Math.Max(1, LineCount) * h, 0, h - 2);
        foreach (var (line, brush) in Marks) context.FillRectangle(brush, new Rect(2, Y(line), Bounds.Width - 2, 3));
        if (CaretLine > 0) context.FillRectangle(CaretBrush, new Rect(0, Y(CaretLine), Bounds.Width, 2));
    }
}
