using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CodeNova.App.Services;

namespace CodeNova.App.Controls;

/// <summary>
/// Hint line under a setting: a filled round "i" in the accent color, centered on the first text line, then the text.
/// Line height is fixed so icon and text always sit on the same level. All hints disappear together when
/// "Show hints" is off (settings, quick settings, setup option).
/// </summary>
public sealed class HintText : Grid
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<HintText, string?>(nameof(Text));

    /// <summary>Raised when the "Show hints" setting changes.</summary>
    public static event Action? VisibilityChanged;

    public static void RaiseVisibilityChanged() => VisibilityChanged?.Invoke();

    private const double LineHeight = 16;
    private const double IconSize = 14;

    private readonly TextBlock _text;
    private readonly Border _badge;
    private readonly TextBlock _letter;

    public HintText()
    {
        ColumnDefinitions = new ColumnDefinitions("Auto,*");
        Margin = new Thickness(0, 3, 0, 0);
        _letter = new TextBlock
        {
            Text = "i",
            FontSize = 10.5,
            FontWeight = FontWeight.Bold,
            FontFamily = new FontFamily("Segoe UI, Inter, sans-serif"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            LineHeight = IconSize,
            Margin = new Thickness(0, 0, 0, 0.5)
        };
        _badge = new Border
        {
            Width = IconSize,
            Height = IconSize,
            CornerRadius = new CornerRadius(IconSize / 2),
            // Centered on the first line: (line height − icon) / 2.
            Margin = new Thickness(0, (LineHeight - IconSize) / 2, 7, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = _letter
        };
        _text = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Top,
            LineHeight = LineHeight,
            FontSize = 11.5,
            Margin = new Thickness(0)
        };
        SetColumn(_text, 1);
        Children.Add(_badge);
        Children.Add(_text);
        IsVisible = AppHost.Settings.ShowHints;
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) _text.Text = change.GetNewValue<string?>();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        VisibilityChanged += Update;
        AppHost.Theme.Changed += ApplyColors;
        ApplyColors();
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        VisibilityChanged -= Update;
        AppHost.Theme.Changed -= ApplyColors;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Accent circle, the "i" in the editor background color so it stands out on every accent and theme.</summary>
    private void ApplyColors()
    {
        var theme = AppHost.Theme;
        _badge.Background = theme.Brush("AccentText");
        _letter.Foreground = theme.Brush("BgEditor");
        _text.Foreground = theme.Brush("TextSecondary");
    }

    private void Update() => IsVisible = AppHost.Settings.ShowHints;
}
