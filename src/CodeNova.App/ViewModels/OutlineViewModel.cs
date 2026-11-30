using System.Collections.ObjectModel;
using Avalonia;
using CodeNova.App.Editor;
using CodeNova.Core.Lsp;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CodeNova.App.ViewModels;

public sealed partial class OutlineItem(LspSymbol symbol, string icon) : ObservableObject
{
    public LspSymbol Symbol { get; } = symbol;
    public string Name => Symbol.Name;
    public string? Detail => Symbol.Detail;
    public string Icon { get; } = icon;
    public Thickness Indent => new(Math.Min(8, Symbol.Depth) * 14, 0, 0, 0);

    [ObservableProperty]
    private bool _isCurrent;
}

/// <summary>Outline of the active file (side bar): symbols from the language server or the pattern fallback.</summary>
public sealed partial class OutlineViewModel(MainWindowViewModel owner) : ObservableObject, IDisposable
{
    private EditorTabViewModel? _tab;
    private CodeEditor? _editor;
    private bool _isActive;

    public ObservableCollection<OutlineItem> Items { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private int _count;

    [ObservableProperty]
    private string _fileName = "";

    public bool IsEmpty => Count == 0;

    /// <summary>The panel is visible: symbols are computed only then (or for breadcrumbs).</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            CodeEditor.OutlineViewers += value ? 1 : -1;
            if (value)
            {
                Attach(_tab?.Editor);
                _editor?.RequestSymbols();
            }
            else
            {
                Attach(null);
            }
        }
    }

    public void SetTab(EditorTabViewModel? tab)
    {
        _tab = tab;
        FileName = tab?.Document.Title ?? "";
        if (!_isActive) return;
        Attach(tab?.Editor);
        _editor?.RequestSymbols();
        // The editor of a newly selected tab is created when its view is shown – try again after layout.
        if (tab is not null && tab.Editor is null)
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_tab != tab || !_isActive) return;
                Attach(tab.Editor);
                _editor?.RequestSymbols();
            }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void Attach(CodeEditor? editor)
    {
        if (_editor is not null)
        {
            _editor.SymbolsChanged -= Rebuild;
            _editor.CaretMoved -= MarkCurrent;
        }

        _editor = editor;
        if (_editor is not null)
        {
            _editor.SymbolsChanged += Rebuild;
            _editor.CaretMoved += MarkCurrent;
        }

        Rebuild();
    }

    private void Rebuild()
    {
        Items.Clear();
        if (_editor is not null)
        {
            foreach (var s in _editor.Symbols.Take(5000)) Items.Add(new OutlineItem(s, MainWindowViewModel.SymbolIconOf(s.Kind)));
        }

        Count = Items.Count;
        MarkCurrent();
    }

    private void MarkCurrent()
    {
        if (_editor is null || Items.Count == 0) return;
        var path = _editor.SymbolPathAt(_editor.Editor.TextArea.Caret.Line);
        var current = path.Count > 0 ? path[^1] : null;
        foreach (var i in Items) i.IsCurrent = ReferenceEquals(i.Symbol, current);
    }

    [RelayCommand]
    private void Go(OutlineItem? item)
    {
        if (item is null || _editor is null) return;
        EditorActions.GoToLine(_editor.Editor, item.Symbol.Range.Start.Line + 1, item.Symbol.Range.Start.Character + 1);
        _editor.FocusEditor();
    }

    public void Dispose()
    {
        IsActive = false;
        _ = owner;
    }
}
