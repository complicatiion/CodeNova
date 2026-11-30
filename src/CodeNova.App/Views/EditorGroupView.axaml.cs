using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CodeNova.App.Services;
using CodeNova.App.ViewModels;
using CodeNova.Platform;
using CommunityToolkit.Mvvm.Input;

namespace CodeNova.App.ViewModels
{
    /// <summary>Recent file on the welcome page.</summary>
    public sealed class RecentItem(string path, ICommand open)
    {
        public string Path { get; } = path;
        public string Name => System.IO.Path.GetFileName(Path);
        public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
        public string Icon => FileIcons.For(Path);
        public ICommand Open { get; } = open;
    }
}

namespace CodeNova.App.Views
{
    /// <summary>Tab strip and content of one editor group: select, close (middle click), reorder by dragging, drop on the
    /// other group, drag out of the window to open the tab in a new window (or onto another CodeNova window).</summary>
    public partial class EditorGroupView : UserControl
    {
        private TabViewModel? _dragTab;
        private Point _dragStart;
        private bool _dragging;

        public EditorGroupView()
        {
            InitializeComponent();
            DataContextChanged += (_, _) => Hook();
            // Clicks anywhere in the group make it the active one.
            AddHandler(PointerPressedEvent, (_, _) =>
            {
                if (Group is { } g) g.Owner.SetActiveGroup(g);
            }, RoutingStrategies.Tunnel);
        }

        private EditorGroupViewModel? Group => DataContext as EditorGroupViewModel;

        private EditorGroupViewModel? _hooked;

        private void Hook()
        {
            if (_hooked is not null) _hooked.PropertyChanged -= OnGroupChanged;
            _hooked = Group;
            if (_hooked is not null) _hooked.PropertyChanged += OnGroupChanged;
            UpdateRecent();
            Crumbs.SetTab(_hooked?.Selected as EditorTabViewModel);
        }

        private void OnGroupChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(EditorGroupViewModel.IsEmpty)) UpdateRecent();
            if (e.PropertyName == nameof(EditorGroupViewModel.Selected))
            {
                BringSelectedIntoView();
                Crumbs.SetTab(Group?.Selected as EditorTabViewModel);
                // Tab switch: a quick fade from 60 % instead of a hard cut (content is not moved – editors stay crisp).
                // Native web views ignore opacity: no fade for the preview.
                if (Group?.Selected is not null and not PreviewTabViewModel) CodeNova.App.Controls.Motion.Play(Page, CodeNova.App.Controls.MotionFrom.None, CodeNova.App.Controls.Motion.Fast, 0.6);
            }
        }

        private void UpdateRecent()
        {
            if (Group is not { IsEmpty: true } g) return;
            var open = new AsyncRelayCommand<string?>(async p =>
            {
                if (p is not null) await g.Owner.OpenPathAsync(p, g);
            });
            var items = AppHost.Settings.RecentFiles.Take(8).Select(p => new RecentItem(p, new RelayCommand(() => open.Execute(p)))).ToList();
            RecentList.ItemsSource = items;
            RecentBlock.IsVisible = items.Count > 0;
        }

        private void BringSelectedIntoView()
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (Group?.Selected is not { } tab) return;
                var index = Group.Tabs.IndexOf(tab);
                if (index >= 0 && TabItems.ContainerFromIndex(index) is { } c) c.BringIntoView();
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        }

        private static TabViewModel? TabOf(object? sender) => (sender as StyledElement)?.DataContext as TabViewModel;

        // ---- Pointer: select, middle-click close, drag

        private async void TabPressed(object? sender, PointerPressedEventArgs e)
        {
            if (TabOf(sender) is not { } tab || Group is not { } g) return;
            var props = e.GetCurrentPoint(this).Properties;
            if (props.IsMiddleButtonPressed)
            {
                e.Handled = true;
                await g.Owner.CloseTabAsync(tab);
                return;
            }

            if (!props.IsLeftButtonPressed) return;
            g.Selected = tab;
            g.Owner.SetActiveGroup(g);
            _dragTab = tab;
            _dragStart = e.GetPosition(this);
            _dragging = false;
        }

        private void TabMoved(object? sender, PointerEventArgs e)
        {
            if (_dragTab is null || Group is not { } g) return;
            var pos = e.GetPosition(this);
            if (!_dragging)
            {
                if (Math.Abs(pos.X - _dragStart.X) < 6 && Math.Abs(pos.Y - _dragStart.Y) < 6) return;
                _dragging = true;
                Cursor = new Cursor(StandardCursorType.DragMove);
            }

            // Reorder live while the pointer is over this strip.
            var inStrip = Strip.Bounds.Contains(e.GetPosition(Strip.Parent as Visual ?? this));
            if (!inStrip) return;
            var x = e.GetPosition(TabItems).X;
            for (var i = 0; i < g.Tabs.Count; i++)
            {
                if (TabItems.ContainerFromIndex(i) is not { } c) continue;
                var b = c.Bounds;
                if (x >= b.X && x < b.Right)
                {
                    if (g.Tabs[i] != _dragTab) g.Move(_dragTab, i);
                    break;
                }
            }
        }

        private void TabReleased(object? sender, PointerReleasedEventArgs e)
        {
            var tab = _dragTab;
            var dragging = _dragging;
            EndDrag();
            if (tab is null || !dragging || Group is not { } g || TopLevel.GetTopLevel(this) is not MainWindow window) return;

            var screen = this.PointToScreen(e.GetPosition(this));
            var local = window.PointToClient(screen);
            var inside = local.X >= 0 && local.Y >= 0 && local.X < window.Bounds.Width && local.Y < window.Bounds.Height;

            if (inside)
            {
                // Dropped on the other group of this window?
                if (window.InputHitTest(local) is Visual hit && hit.FindAncestorOfType<EditorGroupView>(includeSelf: true) is { } targetView
                    && targetView != this && targetView.Group is { } target)
                {
                    g.Owner.MoveTab(tab, target, target.Tabs.Count);
                }

                return;
            }

            // Dropped on another CodeNova window, or outside: new window at the pointer.
            if (AppHost.Windows.WindowAt(screen, window) is { } other)
            {
                WindowManager.MoveTo(tab, g.Owner, other);
                return;
            }

            g.Owner.TakeOut(tab);
            AppHost.Windows.OpenWithTab(tab, screen);
        }

        private void TabCaptureLost(object? sender, PointerCaptureLostEventArgs e) => EndDrag();

        private void EndDrag()
        {
            _dragTab = null;
            _dragging = false;
            Cursor = null;
        }

        private async void TabCloseClick(object? sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (TabOf(sender) is { } tab && Group is { } g) await g.Owner.CloseTabAsync(tab);
        }

        // ---- Context menu

        private TabViewModel? _menuTab;

        private void TabMenuOpening(object? sender, CancelEventArgs e) => _menuTab = TabOf((sender as ContextMenu)?.PlacementTarget) ?? TabOf(sender);

        private async void TabMenuClose(object? sender, RoutedEventArgs e)
        {
            if (_menuTab is { } t && Group is { } g) await g.Owner.CloseTabAsync(t);
        }

        private void TabMenuCloseOthers(object? sender, RoutedEventArgs e)
        {
            if (_menuTab is { } t && Group is { } g) g.Owner.CloseOthersCommand.Execute(t);
        }

        private void TabMenuCloseAll(object? sender, RoutedEventArgs e)
        {
            if (Group is not { } g) return;
            var owner = g.Owner;
            _ = CloseAllIn(owner, g);
        }

        private static async Task CloseAllIn(MainWindowViewModel owner, EditorGroupViewModel g)
        {
            foreach (var t in g.Tabs.ToList())
            {
                if (!await owner.CloseTabAsync(t)) return;
            }
        }

        private void TabMenuSplitRight(object? sender, RoutedEventArgs e) => SplitFromMenu(false);

        private void TabMenuSplitDown(object? sender, RoutedEventArgs e) => SplitFromMenu(true);

        private void SplitFromMenu(bool down)
        {
            if (_menuTab is not { } t || Group is not { } g) return;
            g.Selected = t;
            g.Owner.SetActiveGroup(g);
            if (down) g.Owner.SplitBelowCommand.Execute(null);
            else g.Owner.SplitRightCommand.Execute(null);
        }

        private void TabMenuNewWindow(object? sender, RoutedEventArgs e)
        {
            if (_menuTab is { } t && Group is { } g) g.Owner.MoveTabToNewWindowCommand.Execute(t);
        }

        private async void TabMenuCopyPath(object? sender, RoutedEventArgs e)
        {
            if (_menuTab is EditorTabViewModel { Document.Path: { } p } && TopLevel.GetTopLevel(this)?.Clipboard is { } cb)
                await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(cb, p);
        }

        private void TabMenuReveal(object? sender, RoutedEventArgs e)
        {
            if (_menuTab is EditorTabViewModel { Document.Path: { } p }) Shell.Reveal(p);
        }
    }
}
