using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CodeNova.App.ViewModels;

/// <summary>A tab strip with its content area. A window has one group, or two side by side / one above the other (split view).</summary>
public sealed partial class EditorGroupViewModel : ObservableObject
{
    public EditorGroupViewModel(MainWindowViewModel owner)
    {
        Owner = owner;
        Tabs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    public MainWindowViewModel Owner { get; }

    public ObservableCollection<TabViewModel> Tabs { get; } = [];

    [ObservableProperty]
    private TabViewModel? _selected;

    [ObservableProperty]
    private bool _isActive;

    public bool IsEmpty => Tabs.Count == 0;

    partial void OnSelectedChanged(TabViewModel? oldValue, TabViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null) newValue.IsSelected = true;
        Owner.OnGroupSelectionChanged(this);
    }

    public void Add(TabViewModel tab, bool select = true, int index = -1)
    {
        if (index < 0 || index > Tabs.Count) Tabs.Add(tab);
        else Tabs.Insert(index, tab);
        if (select) Selected = tab;
    }

    /// <summary>Removes the tab and selects its neighbor (does not close it).</summary>
    public void Remove(TabViewModel tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0) return;
        var wasSelected = Selected == tab;
        Tabs.RemoveAt(index);
        tab.IsSelected = false;
        if (wasSelected) Selected = Tabs.Count == 0 ? null : Tabs[Math.Min(index, Tabs.Count - 1)];
    }

    public void Move(TabViewModel tab, int newIndex)
    {
        var old = Tabs.IndexOf(tab);
        if (old < 0) return;
        newIndex = Math.Clamp(newIndex, 0, Tabs.Count - 1);
        if (old != newIndex) Tabs.Move(old, newIndex);
    }

    public EditorTabViewModel? FindEditor(DocumentModel doc) => Tabs.OfType<EditorTabViewModel>().FirstOrDefault(t => t.Document == doc);
}
