using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using CodeNova.Core.Text;

namespace CodeNova.App.Editor;

/// <summary>
/// Puts a small clickable color block in front of every color literal (#hex, rgb(), hsl()) on the visible lines.
/// Only visible lines are scanned (AvaloniaEdit builds visual lines on demand), so large files cost nothing extra.
/// </summary>
public sealed class ColorSwatchGenerator : VisualLineElementGenerator
{
    private readonly Action<TextAnchor, Control> _clicked;

    public ColorSwatchGenerator(Action<TextAnchor, Control> clicked) => _clicked = clicked;

    public ColorScanOptions Options { get; set; }

    public double Size { get; set; } = 11;

    public IBrush? BorderBrush { get; set; }

    public override int GetFirstInterestedOffset(int startOffset)
    {
        var line = CurrentContext.VisualLine.LastDocumentLine;
        var lineStart = CurrentContext.VisualLine.FirstDocumentLine.Offset;
        var end = line.EndOffset;
        if (startOffset >= end || end - lineStart > 20_000) return -1; // minified one-liners: skip
        var text = CurrentContext.Document.GetText(lineStart, end - lineStart);
        var match = ColorLiterals.FindFirst(text, startOffset - lineStart, text.Length, Options);
        return match is null ? -1 : lineStart + match.Index;
    }

    public override VisualLineElement? ConstructElement(int offset)
    {
        var line = CurrentContext.Document.GetLineByOffset(offset);
        var text = CurrentContext.Document.GetText(offset, Math.Min(64, line.EndOffset - offset));
        var match = ColorLiterals.FindFirst(text, 0, text.Length, Options);
        if (match is null || match.Index != 0) return null;

        var c = match.Color;
        var anchor = CurrentContext.Document.CreateAnchor(offset);
        var swatch = new Border
        {
            Width = Size,
            Height = Size,
            Margin = new Thickness(1, 0, 4, 0),
            CornerRadius = new CornerRadius(2),
            BorderThickness = new Thickness(1),
            BorderBrush = BorderBrush,
            Background = new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B)),
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };
        swatch.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(swatch).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            _clicked(anchor, swatch);
        };
        return new InlineObjectElement(0, swatch);
    }
}
