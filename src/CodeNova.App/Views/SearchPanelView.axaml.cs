using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using CodeNova.App.ViewModels;

namespace CodeNova.App.Views;

public partial class SearchPanelView : UserControl
{
    private SearchViewModel? _hooked;

    public SearchPanelView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_hooked is not null) _hooked.FocusRequested -= FocusQuery;
            _hooked = DataContext as SearchViewModel;
            if (_hooked is not null) _hooked.FocusRequested += FocusQuery;
        };
    }

    private void FocusQuery() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        QueryBox.Focus();
        QueryBox.SelectAll();
    }, Avalonia.Threading.DispatcherPriority.Loaded);

    private void QueryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _hooked is { } vm)
        {
            vm.RunCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _hooked is { } vm2)
        {
            vm2.CancelSearch();
        }
    }

    private void ResultTapped(object? sender, TappedEventArgs e)
    {
        // A click on the remove button must not open the hit.
        if ((e.Source as Avalonia.Visual).FindAncestorOfType<Button>(includeSelf: true) is not null) return;
        if (e.Source is Avalonia.StyledElement { DataContext: SearchLineResult line }) _hooked?.OpenResultCommand.Execute(line);
    }

    private void ResultKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ResultTree.SelectedItem is { } item)
        {
            _hooked?.OpenResultCommand.Execute(item);
            e.Handled = true;
        }
    }
}
