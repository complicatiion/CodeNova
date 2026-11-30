using CodeNova.App.Controls;
using CodeNova.App.Editor;
using CodeNova.App.Localization;
using CodeNova.App.Services;
using CodeNova.App.Views;
using CodeNova.Core.Files;
using CodeNova.Core.Lsp;
using CodeNova.Core.Search;
using CodeNova.Core.Text;
using CommunityToolkit.Mvvm.Input;

namespace CodeNova.App.ViewModels;

/// <summary>An entry of quick open: workspace file (relative path) or an open document.</summary>
public sealed record QuickOpenItem(string Path, string Display, string? Folder, bool IsOpen);

/// <summary>A reference / symbol entry for the pick lists.</summary>
public sealed record LocationItem(string Path, int Line, int Column, string Text, string? Detail, string Icon);

/// <summary>Command palette, quick open, go to symbol, references, formatting and rename.</summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The window builds the palette from its menus.</summary>
    public event Action? CommandPaletteRequested;

    [RelayCommand]
    private void ShowCommandPalette() => CommandPaletteRequested?.Invoke();

    /// <summary>Ctrl+P: files of the folder (fuzzy), "name:line" jumps to a line.</summary>
    [RelayCommand]
    private async Task QuickOpen()
    {
        if (Window is null) return;
        var items = new List<QuickOpenItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var doc in AllTabs.OfType<EditorTabViewModel>().Select(t => t.Document).Where(d => d.Path is not null).Distinct())
        {
            if (seen.Add(doc.Path!)) items.Add(new QuickOpenItem(doc.Path!, Path.GetFileName(doc.Path!), Path.GetDirectoryName(doc.Path!), true));
        }

        if (Explorer.RootPath is { } root)
        {
            var settings = AppHost.Settings;
            var hidden = settings.ExplorerHidden.Concat(settings.HideUnityMeta ? new[] { "*.meta" } : Array.Empty<string>());
            var filter = new PathFilter(null, string.Join(',', hidden), settings.SearchSkipFolders.Concat(settings.ExplorerHidden));
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var files = await Task.Run(() =>
            {
                var list = new List<string>();
                try
                {
                    foreach (var f in TextSearch.EnumerateFiles(root, filter, cts.Token))
                    {
                        list.Add(f);
                        if (list.Count >= 50_000) break;
                    }
                }
                catch (OperationCanceledException)
                {
                }

                return list;
            });
            foreach (var f in files)
            {
                if (!seen.Add(f)) continue;
                var rel = Path.GetRelativePath(root, f);
                items.Add(new QuickOpenItem(f, rel, null, false));
            }
        }

        string typed = "";
        var pick = await Dialogs.Pick(Window, Loc.T("QuickOpen.Title"), Loc.T("QuickOpen.Hint"), items,
            i => i.Display, i => i.IsOpen ? Loc.T("QuickOpen.Open") : i.Folder, i => i.IsOpen ? "file-pen" : FileIcons.For(i.Path),
            (i, q) =>
            {
                var (query, _, _) = SplitLine(q);
                var s = Fuzzy.Score(i.Display, query);
                return s < 0 ? -1 : s + (i.IsOpen ? 50 : 0);
            }, t => typed = t, width: 620);
        if (pick is null) return;
        var (_, line, col) = SplitLine(typed);
        if (line > 0) await OpenAtLineAsync(pick.Path, line, col);
        else await OpenPathAsync(pick.Path);
    }

    /// <summary>"main.ts:12:4" → ("main.ts", 12, 4); without a number the line is 0.</summary>
    private static (string Query, int Line, int Column) SplitLine(string q)
    {
        var m = System.Text.RegularExpressions.Regex.Match(q, @"^(.*?):(\d+)(?::(\d+))?\s*$");
        if (!m.Success) return (q, 0, 1);
        return (m.Groups[1].Value, int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture),
            m.Groups[3].Success ? int.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture) : 1);
    }

    public static string SymbolIconOf(int kind) => SymbolIcon(kind);

    private static string SymbolIcon(int kind) => kind switch
    {
        5 or 10 or 11 or 23 => "braces",  // class, enum, interface, struct
        6 or 9 or 12 => "box",            // method, constructor, function
        7 or 8 or 13 or 14 => "tag",      // property, field, variable, constant
        2 or 3 or 4 => "package",         // module, namespace, package
        24 => "zap",                      // event
        _ => "hash"
    };

    /// <summary>Ctrl+R: symbols of the active file (language server, otherwise a simple pattern).</summary>
    [RelayCommand]
    private async Task GoToSymbol()
    {
        if (Window is null || ActiveEditor is not { Editor: { } ed, Document: var doc }) return;
        var symbols = await ed.Assist.SymbolsAsync();
        if (symbols.Count == 0)
        {
            ShowNotice(Loc.T("Symbols.None"));
            return;
        }

        var items = symbols.Select(s => new LocationItem(doc.Path ?? "", s.Range.Start.Line + 1, s.Range.Start.Character + 1,
            new string(' ', Math.Min(8, s.Depth) * 2) + s.Name, s.Detail ?? Loc.F("Symbols.Line", s.Range.Start.Line + 1), SymbolIcon(s.Kind))).ToList();
        var pick = await Dialogs.Pick(Window, Loc.T("Symbols.Title"), Loc.T("Symbols.Hint"), items, i => i.Text, i => i.Detail, i => i.Icon,
            (i, q) => q.Length == 0 ? 0 : Fuzzy.Score(i.Text.Trim(), q), width: 560);
        if (pick is not null) EditorActions.GoToLine(ed.Editor, pick.Line, pick.Column);
    }

    /// <summary>Shift+F12: references of the symbol at the caret.</summary>
    [RelayCommand]
    private async Task FindReferences()
    {
        if (Window is null || ActiveEditor?.Editor is not { } ed) return;
        var refs = await ed.Assist.ReferencesAsync();
        if (refs.Count == 0)
        {
            ShowNotice(Loc.T("References.None"));
            return;
        }

        var items = refs.Select(r => new LocationItem(r.Path, r.Range.Start.Line + 1, r.Range.Start.Character + 1,
            LinePreview(r.Path, r.Range.Start.Line), $"{Path.GetFileName(r.Path)}:{r.Range.Start.Line + 1}", "arrow-up-right")).ToList();
        var pick = await Dialogs.Pick(Window, Loc.F("References.Title", refs.Count), Loc.T("Symbols.Hint"), items, i => i.Text, i => i.Detail, i => i.Icon, width: 680);
        if (pick is not null) await OpenAtLineAsync(pick.Path, pick.Line, pick.Column);
    }

    /// <summary>Text of a line (open document first, else the file).</summary>
    private static string LinePreview(string path, int line)
    {
        try
        {
            if (DocumentManager.Find(path) is { } doc)
            {
                var d = doc.Document;
                if (line + 1 <= d.LineCount) return d.GetText(d.GetLineByNumber(line + 1)).Trim();
            }

            return File.ReadLines(path).Skip(line).FirstOrDefault()?.Trim() ?? "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>Shift+Alt+F: format with the language server.</summary>
    [RelayCommand]
    private async Task FormatDocument()
    {
        if (ActiveEditor?.Editor is not { } ed) return;
        if (!await ed.Assist.FormatAsync()) ShowNotice(Loc.T("Format.None"));
    }

    /// <summary>F2 in the editor: rename the symbol in all files (language server).</summary>
    [RelayCommand]
    private async Task RenameSymbol()
    {
        if (Window is null || ActiveEditor?.Editor is not { } ed) return;
        if (!ed.Assist.CanRename)
        {
            ShowNotice(Loc.T("Rename.None"));
            return;
        }

        var name = await Dialogs.Input(Window, Loc.T("Rename.Title"), Loc.T("Rename.Label"), ed.Assist.WordAtCaret(), Loc.T("Rename.Do"), "pencil");
        if (string.IsNullOrWhiteSpace(name)) return;
        var changes = await ed.Assist.RenameAsync(name.Trim());
        if (changes is null || changes.Count == 0)
        {
            ShowNotice(Loc.T("Rename.Nothing"));
            return;
        }

        int files = 0, failed = 0;
        foreach (var (path, edits) in changes)
        {
            try
            {
                if (DocumentManager.Find(path) is { } doc)
                {
                    // Open documents change in the editor (undoable); the user saves.
                    var editor = AllTabs.OfType<EditorTabViewModel>().FirstOrDefault(t => t.Document == doc)?.Editor;
                    if (editor is not null) editor.Assist.ApplyEdits(edits);
                    else doc.Document.Replace(0, doc.Document.TextLength, LspClient.ApplyEdits(doc.Document.Text, edits));
                }
                else
                {
                    var loaded = TextFile.Load(path);
                    TextFile.Save(path, LspClient.ApplyEdits(loaded.Text, edits), loaded.Encoding);
                }

                files++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
            }
        }

        ShowNotice(failed == 0 ? Loc.F("Rename.Done", files) : Loc.F("Rename.Failed", files, failed));
    }

    /// <summary>Read-only tab with generated text (Git diff …).</summary>
    public void OpenTextTab(string title, string text, string languageId)
    {
        var tab = new EditorTabViewModel(DocumentModel.CreateVirtual(title, text, languageId));
        ActiveGroup.Add(tab);
    }

    [RelayCommand]
    private void FoldAll() => ActiveEditor?.Editor?.FoldAll(true);

    [RelayCommand]
    private void UnfoldAll() => ActiveEditor?.Editor?.FoldAll(false);
}
