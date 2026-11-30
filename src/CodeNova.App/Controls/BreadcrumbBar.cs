using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CodeNova.App.Editor;
using CodeNova.App.Services;
using CodeNova.App.ViewModels;
using CodeNova.App.Views;

namespace CodeNova.App.Controls;

/// <summary>
/// Path › file › symbol bar above an editor. Folder parts reveal the folder in the explorer, symbol parts open
/// "go to symbol". Off in large file mode and when switched off in the settings.
/// </summary>
public sealed class BreadcrumbBar : Border
{
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
    private EditorTabViewModel? _tab;
    private CodeEditor? _editor;
    private string _symbolKey = "";

    public BreadcrumbBar()
    {
        Height = 24;
        Padding = new Thickness(10, 0, 6, 0);
        BorderThickness = new Thickness(0, 0, 0, 1);
        Child = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = _row
        };
        IsVisible = false;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AppHost.EditorSettingsChanged += Rebuild;
        AppHost.Theme.Changed += ApplyTheme;
        ApplyTheme();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        AppHost.EditorSettingsChanged -= Rebuild;
        AppHost.Theme.Changed -= ApplyTheme;
        SetTab(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void ApplyTheme()
    {
        Background = AppHost.Theme.Brush("BgEditor");
        BorderBrush = AppHost.Theme.Brush("Border");
    }

    public void SetTab(EditorTabViewModel? tab)
    {
        if (_tab is not null) _tab.Document.PropertyChanged -= OnDocumentChanged;
        _tab = tab;
        if (_tab is not null) _tab.Document.PropertyChanged += OnDocumentChanged;
        AttachEditor(tab?.Editor);
        if (tab is not null && tab.Editor is null)
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_tab == tab) AttachEditor(tab.Editor);
            }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void AttachEditor(CodeEditor? editor)
    {
        if (_editor is not null)
        {
            _editor.CaretMoved -= OnCaret;
            _editor.SymbolsChanged -= Rebuild;
        }

        _editor = editor;
        if (_editor is not null)
        {
            _editor.CaretMoved += OnCaret;
            _editor.SymbolsChanged += Rebuild;
            _editor.RequestSymbols();
        }

        Rebuild();
    }

    private void OnDocumentChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DocumentModel.Path) or nameof(DocumentModel.IsLarge) or nameof(DocumentModel.Language)) Rebuild();
    }

    /// <summary>Caret moves often: rebuild only when the symbol around it changes.</summary>
    private void OnCaret()
    {
        if (_editor is null) return;
        var key = string.Join('/', _editor.SymbolPathAt(_editor.Editor.TextArea.Caret.Line).Select(s => s.Name + s.Range.Start.Line));
        if (key != _symbolKey) Rebuild();
    }

    private void Rebuild()
    {
        _row.Children.Clear();
        var doc = _tab?.Document;
        IsVisible = AppHost.Settings.Breadcrumbs && doc is { IsLarge: false, IsReadOnly: false };
        if (!IsVisible || doc is null) return;

        var window = TopLevel.GetTopLevel(this) as MainWindow;
        var root = window?.ViewModel.Explorer.RootPath;
        if (doc.Path is { } path)
        {
            var dir = Path.GetDirectoryName(path)!;
            var baseDir = root is not null && path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? root : null;
            var parts = baseDir is null ? [] : Path.GetRelativePath(baseDir, dir).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToList();
            var current = baseDir;
            if (baseDir is not null) Add(Path.GetFileName(baseDir.TrimEnd(Path.DirectorySeparatorChar)), "folder", Reveal(baseDir));
            foreach (var part in parts)
            {
                current = Path.Combine(current!, part);
                Separator();
                Add(part, "folder", Reveal(current));
            }

            if (_row.Children.Count > 0) Separator();
            Add(Path.GetFileName(path), FileIcons.For(path), null);
        }
        else
        {
            Add(doc.Title, "file", null);
        }

        if (_editor is null) return;
        var symbols = _editor.SymbolPathAt(_editor.Editor.TextArea.Caret.Line);
        _symbolKey = string.Join('/', symbols.Select(s => s.Name + s.Range.Start.Line));
        foreach (var s in symbols)
        {
            Separator();
            Add(s.Name, MainWindowViewModel.SymbolIconOf(s.Kind), () => window?.ViewModel.GoToSymbolCommand.Execute(null));
        }
    }

    private Action? Reveal(string folder) => () =>
    {
        if (TopLevel.GetTopLevel(this) is not MainWindow w) return;
        if (!(w.ViewModel.SidebarVisible && w.ViewModel.ShowExplorerPanel)) w.ViewModel.ShowSidebarCommand.Execute("explorer");
        w.ViewModel.Explorer.Reveal(folder, expand: true);
    };

    private void Separator() => _row.Children.Add(new LineIcon { Icon = "chevron-right", Size = 12, Margin = new Thickness(2, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6 });

    private void Add(string text, string icon, Action? click)
    {
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            Children =
            {
                new LineIcon { Icon = icon, Size = 13, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }
            }
        };
        if (click is null)
        {
            content.Margin = new Thickness(4, 0);
            _row.Children.Add(content);
            return;
        }

        var button = new Button { Content = content, Padding = new Thickness(4, 1), MinHeight = 0, VerticalAlignment = VerticalAlignment.Center };
        button.Classes.Add("crumb");
        button.Click += (_, _) => click();
        _row.Children.Add(button);
    }
}
