using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CodeNova.App.Services;
using CodeNova.App.ViewModels;

namespace CodeNova.App.Views;

public partial class BottomPanelView : UserControl
{
    private MainWindowViewModel? _vm;
    private OutputChannel? _channel;

    public BottomPanelView()
    {
        InitializeComponent();
        Term.FontSize = AppHost.Settings.TerminalFontSize;
        Term.Input += data => _vm?.Panel.ActiveTerminal?.SendInput(data);
        Term.GridResized += (c, r) => _vm?.Panel.ActiveTerminal?.OnResized(c, r);
        DataContextChanged += (_, _) => Bind(DataContext as MainWindowViewModel);
    }

    private void Bind(MainWindowViewModel? vm)
    {
        if (_vm is not null) _vm.Panel.PropertyChanged -= OnPanelChanged;
        _vm = vm;
        if (vm is null) return;
        vm.Panel.PropertyChanged += OnPanelChanged;
        WatchChannel(vm.Panel.SelectedChannel);
    }

    private void OnPanelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(BottomPanelViewModel.SelectedChannel):
                WatchChannel(_vm?.Panel.SelectedChannel);
                break;
            case nameof(BottomPanelViewModel.ActiveTerminal) or nameof(BottomPanelViewModel.Tab):
                if (_vm?.Panel is { IsTerminal: true, ActiveTerminal: not null })
                {
                    // The new emulator gets the current grid size; keyboard goes to the terminal.
                    Dispatcher.UIThread.Post(() =>
                    {
                        _vm?.Panel.ActiveTerminal?.OnResized(Term.Columns, Term.Rows);
                        Term.Focus();
                    }, DispatcherPriority.Loaded);
                }

                break;
        }
    }

    private void WatchChannel(OutputChannel? channel)
    {
        if (_channel is not null) _channel.Lines.CollectionChanged -= OnLinesChanged;
        _channel = channel;
        if (channel is not null) channel.Lines.CollectionChanged += OnLinesChanged;
        ScrollToEnd();
    }

    private void OnLinesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add) ScrollToEnd();
    }

    private void ScrollToEnd()
    {
        if (_vm?.Panel.FollowOutput != true || _channel is not { Lines.Count: > 0 } c) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (c.Lines.Count > 0) OutputList.ScrollIntoView(c.Lines[^1]);
        }, DispatcherPriority.Background);
    }

    private void ProblemOpen(object? sender, TappedEventArgs e) => _vm?.Panel.OpenProblemCommand.Execute(ProblemList.SelectedItem as ProblemItem);

    private void ProblemKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _vm?.Panel.OpenProblemCommand.Execute(ProblemList.SelectedItem as ProblemItem);
    }

    private void OutputOpen(object? sender, TappedEventArgs e) => _vm?.Panel.OpenOutputLineCommand.Execute(OutputList.SelectedItem as OutputLine);

    private void OutputKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _vm?.Panel.OpenOutputLineCommand.Execute(OutputList.SelectedItem as OutputLine);
    }

    private void OutputLinkTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: OutputLine line }) _vm?.Panel.OpenOutputLineCommand.Execute(line);
    }
}
