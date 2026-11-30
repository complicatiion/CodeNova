using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using CodeNova.App.Controls;
using CodeNova.App.Services;

namespace CodeNova.App.Editor;

/// <summary>Where a completion entry comes from (sort order and icon).</summary>
public enum CompletionSource
{
    Server,
    Snippet,
    CssClass,
    Word
}

/// <summary>One entry of the completion list. Inserting is done by <see cref="EditorAssist"/> (snippets, ranges).</summary>
public sealed class CompletionItem : ICompletionData
{
    private readonly EditorAssist _assist;
    private Control? _content;

    public CompletionItem(EditorAssist assist, string label, string insert, CompletionSource source, string icon, string? detail = null,
        string? description = null, bool isSnippet = false, double priority = 0, string? filterText = null, (int Start, int End)? range = null)
    {
        _assist = assist;
        Label = label;
        Insert = insert;
        Source = source;
        Icon = icon;
        Detail = detail;
        Documentation = description;
        IsSnippet = isSnippet;
        Priority = priority;
        Text = filterText ?? label;
        Range = range;
    }

    public string Label { get; }
    public string Insert { get; }
    public CompletionSource Source { get; }
    public string Icon { get; }
    public string? Detail { get; }
    public string? Documentation { get; }
    public bool IsSnippet { get; }

    /// <summary>Replace range of a server edit (document offsets); null = the typed word.</summary>
    public (int Start, int End)? Range { get; }

    public IImage? Image => null;

    /// <summary>Filter text (what the typed prefix is matched against).</summary>
    public string Text { get; }

    public double Priority { get; }

    public object Content => _content ??= BuildContent();

    public object? Description => string.IsNullOrWhiteSpace(Documentation) && string.IsNullOrWhiteSpace(Detail)
        ? null
        : new TextBlock
        {
            Text = string.Join("\n\n", new[] { Detail, Documentation }.Where(s => !string.IsNullOrWhiteSpace(s))),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 420,
            FontSize = 12
        };

    private Control BuildContent()
    {
        var theme = AppHost.Theme;
        var panel = new DockPanel { LastChildFill = true, MinWidth = 220 };
        var icon = new LineIcon { Icon = Icon, Size = 13, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        icon.Foreground = Source switch
        {
            CompletionSource.Snippet => theme.Brush("AccentText"),
            CompletionSource.CssClass => theme.Brush("WarningText"),
            _ => theme.Brush("TextSecondary")
        };
        DockPanel.SetDock(icon, Dock.Left);
        panel.Children.Add(icon);
        if (!string.IsNullOrWhiteSpace(Detail))
        {
            var detail = new TextBlock
            {
                Text = Detail.Length > 48 ? Detail[..47] + "…" : Detail,
                Foreground = theme.Brush("TextSecondary"),
                FontSize = 11.5,
                Margin = new Thickness(16, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(detail, Dock.Right);
            panel.Children.Add(detail);
        }

        panel.Children.Add(new TextBlock { Text = Label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        return panel;
    }

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs) =>
        _assist.Accept(this, completionSegment);

    /// <summary>Icon for an LSP CompletionItemKind.</summary>
    public static string IconForKind(int kind) => kind switch
    {
        2 or 3 or 4 => "box",          // method, function, constructor
        5 or 10 => "tag",              // field, property
        6 or 12 or 21 => "hash",       // variable, value, constant
        7 or 8 or 22 or 25 => "braces", // class, interface, struct, type parameter
        9 => "package",                // module
        13 or 20 => "list",            // enum, enum member
        14 => "key",                   // keyword
        15 => "wand-sparkles",         // snippet
        16 => "palette",               // color
        17 or 18 => "file",            // file, reference
        19 => "folder",                // folder
        23 => "zap",                   // event
        24 => "code",                  // operator
        _ => "type"
    };
}
