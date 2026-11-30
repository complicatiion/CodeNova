using AvaloniaEdit;
using AvaloniaEdit.Document;

namespace CodeNova.App.Editor;

/// <summary>Line operations on top of AvaloniaEdit (each is one undo step).</summary>
public static class EditorActions
{
    private static (DocumentLine First, DocumentLine Last) SelectedLines(TextEditor editor)
    {
        var doc = editor.Document;
        var area = editor.TextArea;
        if (area.Selection.IsEmpty)
        {
            var line = doc.GetLineByNumber(area.Caret.Line);
            return (line, line);
        }

        var start = doc.GetLineByOffset(editor.SelectionStart);
        var endOffset = editor.SelectionStart + editor.SelectionLength;
        var end = doc.GetLineByOffset(endOffset);
        // A selection that ends at the start of a line does not include that line.
        if (end.Offset == endOffset && end.LineNumber > start.LineNumber) end = end.PreviousLine;
        return (start, end);
    }

    public static void DuplicateLines(TextEditor editor)
    {
        var doc = editor.Document;
        if (!editor.TextArea.Selection.IsEmpty && !editor.TextArea.Selection.IsMultiline)
        {
            var sel = editor.SelectedText;
            doc.Insert(editor.SelectionStart + editor.SelectionLength, sel);
            return;
        }

        var (first, last) = SelectedLines(editor);
        var text = doc.GetText(first.Offset, last.EndOffset - first.Offset);
        var eol = last.DelimiterLength > 0 ? doc.GetText(last.EndOffset, last.DelimiterLength) : Eol(doc);
        doc.Insert(last.EndOffset, eol + text);
    }

    public static void DeleteLines(TextEditor editor)
    {
        var doc = editor.Document;
        var (first, last) = SelectedLines(editor);
        var start = first.Offset;
        var end = last.EndOffset + last.DelimiterLength;
        // Last line of the document: remove the line break before it instead.
        if (last.DelimiterLength == 0 && first.PreviousLine is { } prev) start = prev.EndOffset;
        doc.Remove(start, end - start);
    }

    public static void MoveLines(TextEditor editor, bool up)
    {
        var doc = editor.Document;
        var (first, last) = SelectedLines(editor);
        var neighbor = up ? first.PreviousLine : last.NextLine;
        if (neighbor is null) return;

        var caretCol = editor.TextArea.Caret.Column;
        var caretLineDelta = editor.TextArea.Caret.Line - first.LineNumber;
        var blockText = doc.GetText(first.Offset, last.EndOffset - first.Offset);
        var neighborText = doc.GetText(neighbor.Offset, neighbor.Length);
        var eol = Eol(doc);

        using (doc.RunUpdate())
        {
            if (up)
            {
                var start = neighbor.Offset;
                var end = last.EndOffset;
                doc.Replace(start, end - start, blockText + eol + neighborText);
                editor.TextArea.Caret.Position = new TextViewPosition(neighbor.LineNumber + caretLineDelta, caretCol);
            }
            else
            {
                var start = first.Offset;
                var end = neighbor.EndOffset;
                doc.Replace(start, end - start, neighborText + eol + blockText);
                editor.TextArea.Caret.Position = new TextViewPosition(first.LineNumber + 1 + caretLineDelta, caretCol);
            }
        }

        editor.TextArea.ClearSelection();
    }

    public static void ChangeCase(TextEditor editor, bool upper)
    {
        if (editor.TextArea.Selection.IsEmpty) return;
        var start = editor.SelectionStart;
        var length = editor.SelectionLength;
        var text = editor.SelectedText;
        editor.Document.Replace(start, length, upper ? text.ToUpperInvariant() : text.ToLowerInvariant());
        editor.Select(start, length);
    }

    public static int TrimTrailingWhitespace(TextDocument doc)
    {
        var count = 0;
        using (doc.RunUpdate())
        {
            for (var line = doc.GetLineByNumber(doc.LineCount); line is not null; line = line.PreviousLine)
            {
                var end = line.EndOffset;
                var pos = end;
                while (pos > line.Offset && doc.GetCharAt(pos - 1) is ' ' or '\t') pos--;
                if (pos < end)
                {
                    doc.Remove(pos, end - pos);
                    count++;
                }
            }
        }

        return count;
    }

    /// <summary>Adds or removes the line comment token on the selected lines (all commented → uncomment).</summary>
    public static void ToggleComment(TextEditor editor, string token)
    {
        if (string.IsNullOrEmpty(token)) return;
        var doc = editor.Document;
        var (first, last) = SelectedLines(editor);
        var lines = new List<DocumentLine>();
        for (var l = first; l is not null && l.LineNumber <= last.LineNumber; l = l.NextLine) lines.Add(l);

        bool IsBlank(DocumentLine l) => string.IsNullOrWhiteSpace(doc.GetText(l));
        int Indent(DocumentLine l)
        {
            var i = l.Offset;
            while (i < l.EndOffset && doc.GetCharAt(i) is ' ' or '\t') i++;
            return i;
        }

        var all = lines.Where(l => !IsBlank(l)).All(l =>
        {
            var i = Indent(l);
            return l.EndOffset - i >= token.Length && doc.GetText(i, token.Length) == token;
        });
        var minIndent = lines.Where(l => !IsBlank(l)).Select(l => Indent(l) - l.Offset).DefaultIfEmpty(0).Min();

        using (doc.RunUpdate())
        {
            foreach (var l in lines.AsEnumerable().Reverse())
            {
                if (IsBlank(l)) continue;
                if (all)
                {
                    var i = Indent(l);
                    var len = token.Length + (i + token.Length < l.EndOffset && doc.GetCharAt(i + token.Length) == ' ' ? 1 : 0);
                    doc.Remove(i, len);
                }
                else
                {
                    doc.Insert(l.Offset + minIndent, token + " ");
                }
            }
        }
    }

    /// <summary>Wraps the selection (or the current line) in a block comment, or removes one around it (HTML, CSS).</summary>
    public static void ToggleBlockComment(TextEditor editor, string open, string close)
    {
        var doc = editor.Document;
        int start, end;
        if (editor.SelectionLength > 0)
        {
            start = editor.SelectionStart;
            end = start + editor.SelectionLength;
        }
        else
        {
            var line = doc.GetLineByOffset(editor.CaretOffset);
            start = line.Offset;
            end = line.EndOffset;
            while (start < end && doc.GetCharAt(start) is ' ' or '\t') start++;
        }

        var text = doc.GetText(start, end - start);
        var trimmed = text.Trim();
        using (doc.RunUpdate())
        {
            if (trimmed.StartsWith(open, StringComparison.Ordinal) && trimmed.EndsWith(close, StringComparison.Ordinal) && trimmed.Length >= open.Length + close.Length)
            {
                var lead = text.Length - text.TrimStart().Length;
                var inner = trimmed[open.Length..^close.Length];
                if (inner.StartsWith(' ')) inner = inner[1..];
                if (inner.EndsWith(' ')) inner = inner[..^1];
                doc.Replace(start + lead, trimmed.Length, inner);
            }
            else
            {
                doc.Replace(start, end - start, open + " " + text + " " + close);
            }
        }
    }

    public static void GoToLine(TextEditor editor, int line, int column = 1)
    {
        var doc = editor.Document;
        line = Math.Clamp(line, 1, doc.LineCount);
        var docLine = doc.GetLineByNumber(line);
        column = Math.Clamp(column, 1, docLine.Length + 1);
        editor.TextArea.ClearSelection();
        editor.TextArea.Caret.Position = new TextViewPosition(line, column);
        editor.ScrollTo(line, column);
        editor.TextArea.Caret.BringCaretToView();
        editor.TextArea.Focus();
    }

    public static void SelectRange(TextEditor editor, int offset, int length)
    {
        var doc = editor.Document;
        offset = Math.Clamp(offset, 0, doc.TextLength);
        length = Math.Clamp(length, 0, doc.TextLength - offset);
        editor.Select(offset, length);
        var loc = doc.GetLocation(offset);
        editor.ScrollTo(loc.Line, loc.Column);
        editor.TextArea.Caret.BringCaretToView();
        editor.TextArea.Focus();
    }

    private static string Eol(TextDocument doc)
    {
        var first = doc.GetLineByNumber(1);
        return first.DelimiterLength > 0 ? doc.GetText(first.EndOffset, first.DelimiterLength) : Environment.NewLine;
    }
}
