using Avalonia.Controls;
using CodeNova.App.Editor;
using CodeNova.App.Localization;
using CodeNova.App.Views;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CodeNova.App.ViewModels;

/// <summary>
/// Base of every tab. The view is created once per tab and kept while the tab lives, so an editor keeps caret,
/// scroll position and folding when you switch tabs. Moving a tab to another group/window drops the view; the
/// next group builds a new one (caret position is carried over).
/// </summary>
public abstract partial class TabViewModel : ObservableObject
{
    private Control? _view;

    protected TabViewModel()
    {
        // Titles like "Settings" or "Untitled-1" follow the UI language.
        Loc.LanguageChanged += RaiseTitle;
    }

    [ObservableProperty]
    private bool _isSelected;

    public abstract string Title { get; }

    public virtual string ToolTip => Title;

    public abstract string Icon { get; }

    public virtual bool IsDirty => false;

    public Control View => _view ??= CreateView();

    protected abstract Control CreateView();

    public virtual void DetachView()
    {
        if (_view is IDisposable d) d.Dispose();
        _view = null;
        OnPropertyChanged(nameof(View));
    }

    /// <summary>Called when the tab is closed for good.</summary>
    public virtual void Close()
    {
        Loc.LanguageChanged -= RaiseTitle;
        DetachView();
    }

    protected void RaiseTitle()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ToolTip));
    }
}

public sealed class EditorTabViewModel : TabViewModel
{
    private int _savedCaret;

    public EditorTabViewModel(DocumentModel document)
    {
        Document = document;
        Document.Users++;
        Document.PropertyChanged += OnDocumentChanged;
    }

    private void OnDocumentChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DocumentModel.Title) or nameof(DocumentModel.Path)) RaiseTitle();
        if (e.PropertyName is nameof(DocumentModel.IsDirty)) OnPropertyChanged(nameof(IsDirty));
        if (e.PropertyName is nameof(DocumentModel.Language)) Editor?.ApplyLanguage();
        if (e.PropertyName is nameof(DocumentModel.IsLarge))
        {
            Editor?.ApplySettings();
            Editor?.ApplyLanguage();
        }
    }

    public DocumentModel Document { get; }

    public override string Title => Document.Title;

    public override string ToolTip => Document.ToolTip;

    public override string Icon => "file-text";

    public override bool IsDirty => Document.IsDirty;

    /// <summary>The editor control when the view exists.</summary>
    public CodeEditor? Editor { get; private set; }

    /// <summary>Raised when caret or selection move (status bar).</summary>
    public event Action? CaretMoved;

    protected override Control CreateView()
    {
        var editor = new CodeEditor();
        editor.Attach(Document);
        editor.CaretMoved += () => CaretMoved?.Invoke();
        if (_savedCaret > 0 && _savedCaret <= Document.Document.TextLength)
        {
            editor.Editor.TextArea.Caret.Offset = _savedCaret;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => editor.Editor.TextArea.Caret.BringCaretToView(), Avalonia.Threading.DispatcherPriority.Loaded);
        }

        Editor = editor;
        return editor;
    }

    public override void DetachView()
    {
        if (Editor is not null) _savedCaret = Editor.Editor.TextArea.Caret.Offset;
        Editor = null;
        base.DetachView();
    }

    public override void Close()
    {
        base.Close();
        // Unsubscribe: the document may live on in other tabs and must not keep this tab alive.
        Document.PropertyChanged -= OnDocumentChanged;
        Document.Users--;
        if (Document.Users <= 0)
        {
            DocumentManager.Unregister(Document);
            Document.Release();
        }
    }

    public void Focus() => Editor?.FocusEditor();
}

/// <summary>Settings tab. Not bound to a window: changes apply to every window, so the tab can move freely.</summary>
public sealed class SettingsTabViewModel : TabViewModel
{
    private SettingsViewModel? _vm;

    public SettingsTabViewModel() => Loc.LanguageChanged += OnLanguage;

    public override string Title => Loc.T("Tab.Settings");

    public override string Icon => "settings";

    private void OnLanguage() => _vm?.RefreshLanguage();

    protected override Control CreateView()
    {
        _vm = new SettingsViewModel();
        return new SettingsView { DataContext = _vm };
    }

    public override void DetachView()
    {
        _vm?.Dispose();
        _vm = null;
        base.DetachView();
    }

    public override void Close()
    {
        Loc.LanguageChanged -= OnLanguage;
        _vm?.Dispose();
        _vm = null;
        base.Close();
    }
}

public sealed class AboutTabViewModel : TabViewModel
{
    public override string Title => Loc.T("Tab.About");

    public override string Icon => "info";

    private AboutViewModel? _vm;

    protected override Control CreateView()
    {
        _vm = new AboutViewModel();
        return new AboutView { DataContext = _vm };
    }

    public override void DetachView()
    {
        _vm?.Dispose();
        _vm = null;
        base.DetachView();
    }

    public override void Close()
    {
        _vm?.Dispose();
        _vm = null;
        base.Close();
    }
}
