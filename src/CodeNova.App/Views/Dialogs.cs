using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using CodeNova.App.Controls;
using CodeNova.App.Localization;
using CodeNova.App.Services;

namespace CodeNova.App.Views;

/// <summary>A dialog button: icon left of the text; the primary action is placed rightmost.</summary>
public sealed record DialogButton(string Id, string Text, string Icon, bool Primary = false, bool Danger = false);

/// <summary>Small modal dialogs built in code (message, confirm, choice, input).</summary>
public static class Dialogs
{
    private static Window Create(string title, out StackPanel body, out StackPanel buttons)
    {
        var window = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            MinWidth = 380,
            MaxWidth = 620,
            Icon = null
        };
        body = new StackPanel { Spacing = 12, Margin = new Thickness(22, 20, 22, 6) };
        buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(22, 10, 22, 18) };
        var footer = new Border { Child = buttons };
        DockPanel.SetDock(footer, Dock.Bottom);
        window.Content = new DockPanel
        {
            Background = AppHost.Theme.Brush("BgContent"),
            Children = { footer, body }
        };
        window.Opened += (_, _) => WindowChrome.Apply(window);
        return window;
    }

    private static Button MakeButton(DialogButton spec)
    {
        var button = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    new LineIcon { Icon = spec.Icon, Size = 15 },
                    new TextBlock { Text = spec.Text, VerticalAlignment = VerticalAlignment.Center }
                }
            },
            MinWidth = 96,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        if (spec.Primary) button.Classes.Add(spec.Danger ? "danger" : "primary");
        return button;
    }

    private static Control Header(string icon, string message, bool danger)
    {
        var text = new SelectableTextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(14, 2, 0, 0),
            MaxWidth = 520,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(text, 1);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Children =
            {
                new Border
                {
                    Width = 36,
                    Height = 36,
                    CornerRadius = new CornerRadius(18),
                    Background = AppHost.Theme.Brush(danger ? "DangerSoft" : "AccentSoft"),
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = new LineIcon { Icon = icon, Size = 18, HorizontalAlignment = HorizontalAlignment.Center, Foreground = AppHost.Theme.Brush(danger ? "DangerText" : "AccentText") }
                },
                text
            }
        };
    }

    /// <summary>Shows buttons (left to right as given) and returns the id of the clicked one, null when closed.</summary>
    public static async Task<string?> Choose(Window owner, string title, string message, string icon, params DialogButton[] options)
    {
        var window = Create(title, out var body, out var buttons);
        body.Children.Add(Header(icon, message, options.Any(o => o is { Primary: true, Danger: true })));
        string? result = null;
        foreach (var o in options)
        {
            var b = MakeButton(o);
            b.Click += (_, _) =>
            {
                result = o.Id;
                window.Close();
            };
            if (o.Primary) b.IsDefault = true;
            if (o.Id == "cancel") b.IsCancel = true;
            buttons.Children.Add(b);
        }

        await window.ShowDialog(owner);
        return result;
    }

    public static Task Info(Window owner, string title, string message) =>
        Choose(owner, title, message, "info", new DialogButton("ok", Loc.T("Ok"), "check", Primary: true));

    public static async Task<bool> Confirm(Window owner, string title, string message, string okText, string icon, bool danger = false) =>
        await Choose(owner, title, message, icon,
            new DialogButton("cancel", Loc.T("Cancel"), "x"),
            new DialogButton("ok", okText, icon, Primary: true, Danger: danger)) == "ok";

    /// <summary>One-line text input; null when cancelled.</summary>
    public static async Task<string?> Input(Window owner, string title, string label, string initial, string okText, string icon)
    {
        var window = Create(title, out var body, out var buttons);
        body.Children.Add(new TextBlock { Text = label, Classes = { "label" } });
        var box = new TextBox { Text = initial, MinWidth = 360 };
        body.Children.Add(box);
        string? result = null;

        var cancel = MakeButton(new DialogButton("cancel", Loc.T("Cancel"), "x"));
        cancel.IsCancel = true;
        cancel.Click += (_, _) => window.Close();
        var ok = MakeButton(new DialogButton("ok", okText, icon, Primary: true));
        ok.IsDefault = true;
        ok.Click += (_, _) =>
        {
            result = box.Text;
            window.Close();
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            result = box.Text;
            window.Close();
        };
        window.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        await window.ShowDialog(owner);
        return result;
    }

    /// <summary>Quick pick: a filter box over a list (tasks, shells …). Enter or double click picks; null when cancelled.</summary>
    public static async Task<T?> Pick<T>(Window owner, string title, string placeholder, IReadOnlyList<T> items, Func<T, string> text, Func<T, string?>? detail = null,
        Func<T, string>? icon = null, Func<T, string, int>? score = null, Action<string>? typed = null, int width = 460) where T : class
    {
        var window = Create(title, out var body, out var buttons);
        var filter = new TextBox { PlaceholderText = placeholder, MinWidth = width, Classes = { "search" } };
        var list = new ListBox { MaxHeight = 420, MinWidth = width, Classes = { "plain" } };
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<T>((item, _) =>
        {
            if (item is null) return new TextBlock();
            var row = new DockPanel { LastChildFill = true };
            var ic = new LineIcon { Icon = icon?.Invoke(item) ?? "chevron-right", Size = 14, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(ic, Dock.Left);
            row.Children.Add(ic);
            if (detail?.Invoke(item) is { Length: > 0 } d)
            {
                var dt = new TextBlock { Text = d, Margin = new Thickness(16, 0, 0, 0), FontSize = 11.5, Foreground = AppHost.Theme.Brush("TextSecondary"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260 };
                DockPanel.SetDock(dt, Dock.Right);
                row.Children.Add(dt);
            }

            row.Children.Add(new TextBlock { Text = text(item), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            return row;
        });
        // Large lists (quick open over big folders): filter on a worker thread after a short pause in typing.
        var big = items.Count > 3000;
        var version = 0;
        var debounce = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        List<T> Filter(string q)
        {
            if (score is not null)
                return items.Select(i => (Item: i, Score: score(i, q))).Where(x => x.Score >= 0)
                    .OrderByDescending(x => x.Score).Take(300).Select(x => x.Item).ToList();
            return (q.Length == 0 ? items : items.Where(i => text(i).Contains(q, StringComparison.OrdinalIgnoreCase))).Take(2000).ToList();
        }

        void Show(List<T> result)
        {
            list.ItemsSource = result;
            list.SelectedIndex = result.Count > 0 ? 0 : -1;
        }

        async void Apply()
        {
            var q = filter.Text ?? "";
            if (!big)
            {
                Show(Filter(q));
                return;
            }

            var mine = ++version;
            var result = await Task.Run(() => Filter(q));
            if (mine == version) Show(result);
        }

        debounce.Tick += (_, _) =>
        {
            debounce.Stop();
            Apply();
        };

        Apply();
        filter.TextChanged += (_, _) =>
        {
            if (!big)
            {
                Apply();
                return;
            }

            debounce.Stop();
            debounce.Start();
        };
        body.Children.Add(filter);
        body.Children.Add(list);
        T? result = null;
        void Done()
        {
            result = list.SelectedItem as T;
            if (result is null) return;
            typed?.Invoke(filter.Text ?? "");
            window.Close();
        }

        filter.KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Down:
                    list.SelectedIndex = Math.Min(list.ItemCount - 1, list.SelectedIndex + 1);
                    e.Handled = true;
                    break;
                case Key.Up:
                    list.SelectedIndex = Math.Max(0, list.SelectedIndex - 1);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    Done();
                    e.Handled = true;
                    break;
            }
        };
        list.DoubleTapped += (_, _) => Done();
        list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Done();
        };
        var cancel = MakeButton(new DialogButton("cancel", Loc.T("Cancel"), "x"));
        cancel.IsCancel = true;
        cancel.Click += (_, _) => window.Close();
        var ok = MakeButton(new DialogButton("ok", Loc.T("Ok"), "check", Primary: true));
        ok.Click += (_, _) => Done();
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        window.Opened += (_, _) => filter.Focus();
        await window.ShowDialog(owner);
        return result;
    }
}
