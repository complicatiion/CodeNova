using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CodeNova.App.Controls;
using CodeNova.App.Localization;
using CodeNova.App.Services;
using CodeNova.App.ViewModels;
using CodeNova.Core.Text;

namespace CodeNova.App.Views;

public partial class MainWindow : Window
{
    private bool _closeConfirmed;
    private bool _checkingExternal;
    private double _sidebarWidth = AppHost.Settings.SidebarWidth;
    private double _bottomHeight = AppHost.Settings.BottomPanelHeight;
    private WindowState _beforeFullScreen = WindowState.Normal;

    public MainWindow()
    {
        InitializeComponent();
        ViewModel = new MainWindowViewModel { Window = this };
        DataContext = ViewModel;
        ViewModel.PropertyChanged += OnViewModelChanged;
        ApplySidebar();
        ApplyBottomPanel();
        BuildGroups();
        _layoutReady = true;

        Opened += (_, _) => WindowChrome.Apply(this);
        Activated += async (_, _) =>
        {
            if (_checkingExternal) return;
            _checkingExternal = true;
            try
            {
                await ViewModel.CheckExternalChangesAsync();
            }
            finally
            {
                _checkingExternal = false;
            }
        };
        AddHandler(DragDrop.DropEvent, WindowDrop);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = DragDropEffects.Copy);
        KeyDown += OnWindowKeyDown;
        ViewModel.CommandPaletteRequested += ShowCommandPalette;
        ApplyWindowIcon();
        AppHost.Theme.Changed += ApplyWindowIcon;
        Closed += (_, _) => AppHost.Theme.Changed -= ApplyWindowIcon;
    }

    /// <summary>
    /// Title bar icon: the neutral logo – white on dark themes (Dark, Mica), black on Light – so it fits every accent
    /// color. The colored brand icon stays for the exe, setup and taskbar shortcut.
    /// </summary>
    private void ApplyWindowIcon()
    {
        try
        {
            var name = AppHost.Theme.IsDark ? "logo-white.png" : "logo-black.png";
            using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://CodeNova/Assets/" + name));
            Icon = new WindowIcon(stream);
        }
        catch (Exception ex) when (ex is IOException or FileNotFoundException or InvalidOperationException)
        {
            // Keep the icon from the XAML.
        }
    }

    /// <summary>One entry of the command palette (built from the menus, so every menu command is in it).</summary>
    private sealed record PaletteEntry(string Text, string? Gesture, System.Windows.Input.ICommand Command, object? Parameter, string Icon);

    private void ScmOpen(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: ScmItem item }) ViewModel.Scm.DiffCommand.Execute(item);
    }

    private void OutlineTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: OutlineItem item }) ViewModel.Outline.GoCommand.Execute(item);
    }

    private async void ShowCommandPalette()
    {
        var entries = new List<PaletteEntry>();
        void Walk(ItemsControl menu, string prefix)
        {
            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                if (item.Header is not string header) continue;
                header = header.Replace("_", "", StringComparison.Ordinal);
                if (item.Command is { } cmd)
                    entries.Add(new PaletteEntry(prefix + header, item.InputGesture?.ToString(), cmd, item.CommandParameter, (item.Icon as LineIcon)?.Icon ?? "chevron-right"));
                else if (item.Items.Count > 0)
                    Walk(item, prefix + header + ": ");
            }
        }

        Walk(MainMenu, "");
        var pick = await Dialogs.Pick(this, Loc.T("Palette.Title"), Loc.T("Palette.Hint"), entries, e => e.Text, e => e.Gesture, e => e.Icon,
            (e, q) => q.Length == 0 ? 0 : CodeNova.Core.Search.Fuzzy.Score(e.Text, q), width: 620);
        if (pick is not null && pick.Command.CanExecute(pick.Parameter)) pick.Command.Execute(pick.Parameter);
    }

    public MainWindowViewModel ViewModel { get; }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainWindowViewModel.SidebarVisible):
                ApplySidebar();
                break;
            case nameof(MainWindowViewModel.BottomPanelVisible):
                ApplyBottomPanel();
                break;
            case nameof(MainWindowViewModel.Secondary) or nameof(MainWindowViewModel.SplitDown):
                BuildGroups();
                break;
        }
    }

    // ---- Layout: side bar, bottom panel, editor groups

    private bool _layoutReady;

    /// <summary>Side bar in/out: the column grows or shrinks smoothly (instant when animations are off or on startup).</summary>
    private void ApplySidebar()
    {
        var col = Columns.ColumnDefinitions[1];
        if (ViewModel.SidebarVisible)
        {
            Sidebar.IsVisible = true;
            SidebarSplitter.IsVisible = true;
            col.MinWidth = 0;
            var target = _sidebarWidth;
            Motion.Size(col, _layoutReady ? 0 : target, target, w => col.Width = new GridLength(w), () => col.MinWidth = 160);
            if (_layoutReady) Motion.Play(Sidebar, MotionFrom.Left);
        }
        else
        {
            if (col.Width.IsAbsolute && col.Width.Value > 0) _sidebarWidth = col.Width.Value;
            col.MinWidth = 0;
            SidebarSplitter.IsVisible = false;
            Motion.Size(col, _layoutReady ? col.Width.Value : 0, 0, w => col.Width = new GridLength(w), () =>
            {
                // Shown again while closing: keep it.
                if (!ViewModel.SidebarVisible) Sidebar.IsVisible = false;
            }, Motion.Fast);
        }
    }

    /// <summary>Bottom panel in/out with a smooth height change.</summary>
    private void ApplyBottomPanel()
    {
        var row = Rows.RowDefinitions[2];
        if (ViewModel.BottomPanelVisible)
        {
            row.MinHeight = 0;
            BottomPanel.IsVisible = true;
            var target = _bottomHeight;
            Motion.Size(row, _layoutReady ? 0 : target, target, h => row.Height = new GridLength(h), () => row.MinHeight = 100);
            if (_layoutReady) Motion.Play(BottomPanel, MotionFrom.Below);
        }
        else
        {
            if (row.Height.IsAbsolute && row.Height.Value > 0) _bottomHeight = row.Height.Value;
            row.MinHeight = 0;
            Motion.Size(row, _layoutReady ? row.Height.Value : 0, 0, h => row.Height = new GridLength(h), () =>
            {
                if (!ViewModel.BottomPanelVisible) BottomPanel.IsVisible = false;
            }, Motion.Fast);
        }
    }

    private readonly Dictionary<EditorGroupViewModel, EditorGroupView> _groupViews = [];

    /// <summary>
    /// One group, or two with a splitter (side by side or one above the other). Group views are kept per group: a new
    /// view for the same group would try to show tab controls that are still parented in the old view.
    /// </summary>
    private EditorGroupView ViewFor(EditorGroupViewModel group)
    {
        if (!_groupViews.TryGetValue(group, out var view))
        {
            view = new EditorGroupView { DataContext = group };
            _groupViews[group] = view;
        }

        return view;
    }

    private void BuildGroups()
    {
        GroupsHost.Children.Clear();
        GroupsHost.RowDefinitions.Clear();
        GroupsHost.ColumnDefinitions.Clear();

        // Release views of groups that are gone (their content presenter lets go of the tab controls).
        foreach (var gone in _groupViews.Keys.Where(g => !ViewModel.Groups.Contains(g)).ToList())
        {
            _groupViews[gone].DataContext = null;
            _groupViews.Remove(gone);
        }

        var first = ViewFor(ViewModel.Primary);
        Grid.SetRow(first, 0);
        Grid.SetColumn(first, 0);
        GroupsHost.Children.Add(first);
        if (ViewModel.Secondary is not { } second) return;

        var other = ViewFor(second);
        Grid.SetRow(other, 0);
        Grid.SetColumn(other, 0);
        var splitter = new GridSplitter { Classes = { "panel" } };
        if (ViewModel.SplitDown)
        {
            GroupsHost.RowDefinitions = new RowDefinitions("*,4,*");
            splitter.ResizeDirection = GridResizeDirection.Rows;
            splitter.Height = 4;
            Grid.SetRow(splitter, 1);
            Grid.SetRow(other, 2);
        }
        else
        {
            GroupsHost.ColumnDefinitions = new ColumnDefinitions("*,4,*");
            splitter.ResizeDirection = GridResizeDirection.Columns;
            splitter.Width = 4;
            Grid.SetColumn(splitter, 1);
            Grid.SetColumn(other, 2);
        }

        GroupsHost.Children.Add(splitter);
        GroupsHost.Children.Add(other);
    }

    // ---- Closing

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (_closeConfirmed || AppHost.Windows.IsExiting)
        {
            SaveLayout();
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        base.OnClosing(e);
        // Hot exit: closing the last window keeps unsaved documents for the next start.
        if (!await ViewModel.ConfirmCloseAsync(hotExit: AppHost.Windows.All.Count == 1)) return;
        _closeConfirmed = true;
        Close();
    }

    private void SaveLayout()
    {
        var s = AppHost.Settings;
        var col = Columns.ColumnDefinitions[1];
        s.SidebarWidth = ViewModel.SidebarVisible && col.Width.IsAbsolute ? col.Width.Value : _sidebarWidth;
        var row = Rows.RowDefinitions[2];
        s.BottomPanelHeight = ViewModel.BottomPanelVisible && row.Height.IsAbsolute ? row.Height.Value : _bottomHeight;
    }

    // ---- Keyboard, full screen, drop

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            ToggleFullScreen();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && WindowState == WindowState.FullScreen)
        {
            ToggleFullScreen();
            e.Handled = true;
        }
    }

    private void FullScreenClick(object? sender, RoutedEventArgs e) => ToggleFullScreen();

    private void ToggleFullScreen()
    {
        if (WindowState == WindowState.FullScreen)
        {
            WindowState = _beforeFullScreen;
        }
        else
        {
            _beforeFullScreen = WindowState;
            WindowState = WindowState.FullScreen;
        }
    }

    private async void WindowDrop(object? sender, DragEventArgs e)
    {
        if (e.Handled) return;
#pragma warning disable CS0618
        if (e.DataTransfer.TryGetFiles() is not { } files) return;
#pragma warning restore CS0618
        e.Handled = true;
        foreach (var f in files)
        {
            if (f.TryGetLocalPath() is { } path) await ViewModel.OpenPathAsync(path);
        }
    }

    // ---- Explorer tree

    /// <summary>One click opens a file or expands / collapses a folder (like VS Code). The chevron handles itself.</summary>
    private void TreeTapped(object? sender, TappedEventArgs e)
    {
        if (Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Avalonia.Controls.Primitives.ToggleButton>(e.Source as Visual, includeSelf: true) is not null) return;
        if (ItemOf(e.Source) is not { } node) return;
        if (node.IsDirectory) node.IsExpanded = !node.IsExpanded;
        else ViewModel.Explorer.OpenCommand.Execute(node);
    }

    private void TreeKeyDown(object? sender, KeyEventArgs e)
    {
        var node = ViewModel.Explorer.Selected;
        if (node is null) return;
        switch (e.Key)
        {
            case Key.Enter:
                ViewModel.Explorer.OpenCommand.Execute(node);
                e.Handled = true;
                break;
            case Key.F2:
                ViewModel.Explorer.RenameCommand.Execute(node);
                e.Handled = true;
                break;
            case Key.Delete:
                ViewModel.Explorer.DeleteCommand.Execute(node);
                e.Handled = true;
                break;
        }
    }

    private static FileNode? ItemOf(object? source) =>
        source is StyledElement { DataContext: FileNode node } ? node : (source as Visual)?.GetVisualParentNode();

    // ---- Dynamic menus

    private void RecentMenuOpened(object? sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, RecentMenu)) return;
        var items = new List<object>();
        var s = AppHost.Settings;
        foreach (var folder in s.RecentFolders.Take(8))
            items.Add(MenuEntry(folder, "folder", ViewModel.OpenRecentCommand, folder));
        if (s.RecentFolders.Count > 0 && s.RecentFiles.Count > 0) items.Add(new Separator());
        foreach (var file in s.RecentFiles.Take(15))
            items.Add(MenuEntry(file, FileIcons.For(file), ViewModel.OpenRecentCommand, file));
        if (items.Count == 0) items.Add(new MenuItem { Header = Loc.T("Menu.NoRecent"), IsEnabled = false });
        items.Add(new Separator());
        items.Add(MenuEntry(Loc.T("Menu.ClearRecent"), "eraser", ViewModel.ClearRecentCommand, null));
        Fill(RecentMenu, items);
    }

    private void EncodingMenuOpened(object? sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, EncodingMenu)) return;
        Fill(EncodingMenu, BuildEncodingItems());
    }

    private static void Fill(MenuItem menu, IEnumerable<object> items)
    {
        menu.Items.Clear();
        foreach (var item in items) menu.Items.Add(item);
    }

    private List<object> BuildEncodingItems()
    {
        var items = new List<object>();
        var doc = ViewModel.ActiveEditor?.Document;
        if (doc is null)
        {
            items.Add(new MenuItem { Header = Loc.T("Menu.NoDocument"), IsEnabled = false });
            return items;
        }

        items.Add(new MenuItem { Header = Loc.F("Menu.CurrentEncoding", doc.Encoding.Short), IsEnabled = false, Icon = new LineIcon { Icon = "check" } });
        var reopen = new MenuItem { Header = Loc.T("Menu.ReopenWith"), Icon = new LineIcon { Icon = "refresh-cw" }, IsEnabled = doc.Path is not null };
        var save = new MenuItem { Header = Loc.T("Menu.SaveWith"), Icon = new LineIcon { Icon = "save" } };
        reopen.ItemsSource = TextEncodings.All.Select(enc => MenuEntry(enc.Name, enc.Id == doc.Encoding.Id ? "check" : null, ViewModel.ReopenWithEncodingCommand, enc)).ToList();
        save.ItemsSource = TextEncodings.All.Select(enc => MenuEntry(enc.Name, enc.Id == doc.Encoding.Id ? "check" : null, ViewModel.SaveWithEncodingCommand, enc)).ToList();
        items.Add(reopen);
        items.Add(save);
        items.Add(MenuEntry(Loc.T("Menu.ConvertUtf8"), "file-text", ViewModel.SaveWithEncodingCommand, TextEncodings.Utf8));
        items.Add(new Separator());
        items.Add(new MenuItem { Header = Loc.F("Menu.CurrentEol", LineEndings.Label(doc.LineEnding)), IsEnabled = false, Icon = new LineIcon { Icon = "corner-down-left" } });
        items.Add(MenuEntry(Loc.T("Menu.EolCrLf"), doc.LineEnding == LineEnding.CrLf ? "check" : null, ViewModel.ConvertLineEndingsCommand, "CRLF"));
        items.Add(MenuEntry(Loc.T("Menu.EolLf"), doc.LineEnding == LineEnding.Lf ? "check" : null, ViewModel.ConvertLineEndingsCommand, "LF"));
        items.Add(MenuEntry(Loc.T("Menu.EolCr"), doc.LineEnding == LineEnding.Cr ? "check" : null, ViewModel.ConvertLineEndingsCommand, "CR"));
        return items;
    }

    private static MenuItem MenuEntry(string header, string? icon, System.Windows.Input.ICommand command, object? parameter) => new()
    {
        Header = header,
        Icon = icon is null ? null : new LineIcon { Icon = icon },
        Command = command,
        CommandParameter = parameter
    };

    // ---- Status bar flyouts

    private void EncodingClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control c) new MenuFlyout { ItemsSource = BuildEncodingItems().Take(4).ToList(), Placement = PlacementMode.TopEdgeAlignedRight }.ShowAt(c);
    }

    private void LineEndingClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control c) new MenuFlyout { ItemsSource = BuildEncodingItems().Skip(5).ToList(), Placement = PlacementMode.TopEdgeAlignedRight }.ShowAt(c);
    }

    private void IndentClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control c) return;
        var s = AppHost.Settings;
        var items = new List<object>();
        foreach (var n in new[] { 2, 4, 8 })
            items.Add(MenuEntry(Loc.F("Status.Spaces", n), s.InsertSpaces && s.TabSize == n ? "check" : null, ViewModel.SetIndentationCommand, "s" + n));
        items.Add(new Separator());
        foreach (var n in new[] { 2, 4, 8 })
            items.Add(MenuEntry(Loc.F("Status.TabSize", n), !s.InsertSpaces && s.TabSize == n ? "check" : null, ViewModel.SetIndentationCommand, "t" + n));
        new MenuFlyout { ItemsSource = items, Placement = PlacementMode.TopEdgeAlignedRight }.ShowAt(c);
    }

    /// <summary>Language picker with a filter box (the TextMate grammar list is long).</summary>
    private void LanguageClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control c) return;
        var filter = new TextBox { PlaceholderText = Loc.T("Status.FilterLanguages"), Classes = { "search" } };
        // Recently picked languages first.
        var ordered = Languages.PickerOrder();
        var list = new ListBox { MaxHeight = 360, Width = 280, ItemsSource = ordered, Classes = { "plain" } };
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<LanguageInfo>((l, _) => new TextBlock { Text = l?.Name ?? "" });
        var flyout = new Flyout
        {
            Placement = PlacementMode.TopEdgeAlignedRight,
            Content = new StackPanel { Spacing = 8, Width = 280, Children = { filter, list } }
        };
        filter.TextChanged += (_, _) =>
        {
            var q = filter.Text ?? "";
            list.ItemsSource = q.Length == 0 ? ordered : ordered.Where(l => l.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || l.Id.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        };
        void Pick()
        {
            if (list.SelectedItem is LanguageInfo lang) ViewModel.SetLanguageCommand.Execute(lang);
            flyout.Hide();
        }

        list.Tapped += (_, _) => Pick();
        list.KeyDown += (_, k) =>
        {
            if (k.Key == Key.Enter) Pick();
        };
        filter.KeyDown += (_, k) =>
        {
            if (k.Key == Key.Down)
            {
                list.SelectedIndex = 0;
                list.Focus();
            }
            else if (k.Key == Key.Enter && list.ItemCount > 0)
            {
                list.SelectedIndex = Math.Max(0, list.SelectedIndex);
                Pick();
            }
        };
        flyout.Opened += (_, _) => filter.Focus();
        flyout.ShowAt(c);
    }
}

internal static class VisualNodeExtensions
{
    /// <summary>Nearest FileNode data context up the visual tree (tap on the icon or text of a tree row).</summary>
    public static FileNode? GetVisualParentNode(this Visual visual)
    {
        for (var v = visual; v is not null; v = v.GetVisualParent())
        {
            if (v is TreeViewItem { DataContext: FileNode n }) return n;
        }

        return null;
    }

    private static Visual? GetVisualParent(this Visual v) => Avalonia.VisualTree.VisualExtensions.GetVisualParent(v);
}
