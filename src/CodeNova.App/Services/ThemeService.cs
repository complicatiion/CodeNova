using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using CodeNova.Core.Settings;

namespace CodeNova.App.Services;

/// <summary>
/// Applies the palette (dark/light, accent) as app resources "C.Name" (Color) and "B.Name" (brush), switches the Fluent
/// variant and its accent so check marks, radio buttons and selections use the accent instead of system blue.
/// </summary>
public sealed class ThemeService
{
    private readonly AppSettings _settings;
    private readonly Dictionary<string, Color> _colors = [];

    public ThemeService(AppSettings settings)
    {
        _settings = settings;
        if (Application.Current?.PlatformSettings is { } platform)
            platform.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                if (_settings.Theme == "System" || _settings.SystemAccent) Apply();
            });
    }

    public bool IsDark { get; private set; } = true;

    /// <summary>Mica theme selected (Windows 11 dark gray; translucent where the system applies the backdrop).</summary>
    public bool IsMica { get; private set; }

    public event Action? Changed;

    /// <summary>Accent color of the OS (Windows: personalization accent); null when the platform has none.</summary>
    public static Color? SystemAccentColor =>
        Application.Current?.PlatformSettings?.GetColorValues() is { } v && v.AccentColor1.A > 0 ? Color.FromRgb(v.AccentColor1.R, v.AccentColor1.G, v.AccentColor1.B) : null;

    /// <summary>Accent presets offered in the settings (first = CodeNova default).</summary>
    public static IReadOnlyList<string> AccentPresets { get; } = ["#0891B2", "#2563EB", "#7C3AED", "#DB2777", "#E11D48", "#EA580C", "#CA8A04", "#16A34A", "#0D9488", "#64748B"];

    private static readonly Dictionary<string, string> Dark = new()
    {
        ["BgWindow"] = "#15181E",
        ["BgRail"] = "#111318",
        ["BgPanel"] = "#181B22",
        ["BgContent"] = "#1B1E25",
        ["BgEditor"] = "#1B1E25",
        ["SurfaceCard"] = "#20242C",
        ["SurfaceRaised"] = "#262A33",
        ["SurfaceHover"] = "#2C313B",
        ["Border"] = "#2F343E",
        ["TextPrimary"] = "#E6E9EF",
        ["TextSecondary"] = "#8D95A5",
        ["TextDisabled"] = "#5B6270",
        ["LineNumber"] = "#5B6270",
        ["CurrentLine"] = "#22262E",
        ["DangerText"] = "#FF6B6F",
        ["DangerFill"] = "#D93A3F",
        ["DangerFillHover"] = "#E5484D",
        ["WarningText"] = "#F5B544",
        ["SuccessText"] = "#3DD68C"
    };

    // Windows 11 dark gray (#202020 base, layered surfaces); with the Mica backdrop window, rail and panels turn translucent.
    private static readonly Dictionary<string, string> Mica = new()
    {
        ["BgWindow"] = "#202020",
        ["BgRail"] = "#1C1C1C",
        ["BgPanel"] = "#232323",
        ["BgContent"] = "#272727",
        ["BgEditor"] = "#262626",
        ["SurfaceCard"] = "#2D2D2D",
        ["SurfaceRaised"] = "#323232",
        ["SurfaceHover"] = "#383838",
        ["Border"] = "#3A3A3A",
        ["TextPrimary"] = "#FFFFFF",
        ["TextSecondary"] = "#B8B8B8",
        ["TextDisabled"] = "#787878",
        ["LineNumber"] = "#6E6E6E",
        ["CurrentLine"] = "#2E2E2E",
        ["DangerText"] = "#FF6B6F",
        ["DangerFill"] = "#D93A3F",
        ["DangerFillHover"] = "#E5484D",
        ["WarningText"] = "#F5B544",
        ["SuccessText"] = "#3DD68C"
    };

    private static readonly Dictionary<string, string> Light = new()
    {
        ["BgWindow"] = "#E6E9EE",
        ["BgRail"] = "#DFE2E8",
        ["BgPanel"] = "#ECEEF2",
        ["BgContent"] = "#F4F5F8",
        ["BgEditor"] = "#F7F8FA",
        ["SurfaceCard"] = "#FBFCFD",
        ["SurfaceRaised"] = "#EBEDF1",
        ["SurfaceHover"] = "#E1E4EA",
        ["Border"] = "#D3D7DF",
        ["TextPrimary"] = "#1A1D23",
        ["TextSecondary"] = "#5A6170",
        ["TextDisabled"] = "#A0A6B1",
        ["LineNumber"] = "#A0A6B1",
        ["CurrentLine"] = "#EDEFF3",
        ["DangerText"] = "#C8262C",
        ["DangerFill"] = "#D93A3F",
        ["DangerFillHover"] = "#C8262C",
        ["WarningText"] = "#A86A00",
        ["SuccessText"] = "#16804C"
    };

    public Color ColorOf(string key) => _colors.TryGetValue(key, out var c) ? c : Colors.Gray;

    public IBrush Brush(string key) => new SolidColorBrush(ColorOf(key));

    public static Color ParseOr(string? hex, Color fallback) => Avalonia.Media.Color.TryParse(hex, out var c) ? c : fallback;

    public static Color Mix(Color a, Color b, double t) => Avalonia.Media.Color.FromArgb(
        (byte)Math.Round(a.A + (b.A - a.A) * t), (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    public static Color WithAlpha(Color c, byte alpha) => Avalonia.Media.Color.FromArgb(alpha, c.R, c.G, c.B);

    private static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255d;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    public void Apply()
    {
        IsDark = _settings.Theme switch
        {
            "Light" => false,
            "Mica" => true,
            "System" => Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant != PlatformThemeVariant.Light,
            _ => true
        };

        IsMica = _settings.Theme == "Mica";
        _colors.Clear();
        foreach (var (key, hex) in IsMica ? Mica : IsDark ? Dark : Light) _colors[key] = Avalonia.Media.Color.Parse(hex);

        var accent = _settings.SystemAccent && SystemAccentColor is { } system
            ? system
            : ParseOr(_settings.Accent, Avalonia.Media.Color.Parse(AppSettings.DefaultAccent));
        var white = Colors.White;
        var black = Colors.Black;
        _colors["Accent"] = accent;
        _colors["AccentHover"] = Mix(accent, white, 0.12);
        _colors["AccentPressed"] = Mix(accent, black, 0.15);
        _colors["AccentSoft"] = WithAlpha(accent, IsDark ? (byte)0x38 : (byte)0x26);
        _colors["AccentMenu"] = WithAlpha(accent, IsDark ? (byte)0x55 : (byte)0x38);
        _colors["AccentTab"] = WithAlpha(accent, IsDark ? (byte)0x22 : (byte)0x18);
        _colors["AccentText"] = IsDark ? Mix(accent, white, 0.35) : Mix(accent, black, 0.2);
        _colors["OnAccent"] = Luminance(accent) > 0.45 ? Avalonia.Media.Color.Parse("#111318") : white;
        _colors["Selection"] = WithAlpha(accent, IsDark ? (byte)0x60 : (byte)0x45);
        _colors["SelectionBorder"] = WithAlpha(accent, 0x90);
        _colors["DangerSoft"] = WithAlpha(_colors["DangerText"], 0x30);
        _colors["Bracket"] = WithAlpha(accent, IsDark ? (byte)0x50 : (byte)0x40);
        _colors["Whitespace"] = IsDark ? Avalonia.Media.Color.Parse("#4A505C") : Avalonia.Media.Color.Parse("#B4BAC4");

        var app = Application.Current;
        if (app is null) return;
        foreach (var (key, color) in _colors)
        {
            app.Resources["C." + key] = color;
            app.Resources["B." + key] = new SolidColorBrush(color);
        }

        app.Resources["B.AccentGradient"] = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Mix(accent, white, 0.3), 0),
                new GradientStop(Mix(accent, black, 0.15), 1)
            }
        };

        // Popups (dropdowns, menus, flyouts, tooltips) follow the palette.
        void Alias(string key, string token) => app.Resources[key] = app.Resources["B." + token];
        Alias("ComboBoxDropDownBackground", "SurfaceCard");
        Alias("ComboBoxDropDownBorderBrush", "Border");
        Alias("ComboBoxItemBackgroundPointerOver", "SurfaceHover");
        Alias("ComboBoxItemBackgroundPressed", "AccentMenu");
        Alias("ComboBoxItemBackgroundSelected", "AccentSoft");
        Alias("ComboBoxItemBackgroundSelectedPointerOver", "AccentMenu");
        Alias("ComboBoxItemBackgroundSelectedPressed", "AccentMenu");
        Alias("MenuFlyoutPresenterBackground", "SurfaceCard");
        Alias("MenuFlyoutPresenterBorderBrush", "Border");
        Alias("MenuFlyoutItemBackgroundPointerOver", "AccentMenu");
        Alias("FlyoutPresenterBackground", "SurfaceCard");
        Alias("FlyoutBorderThemeBrush", "Border");
        Alias("ToolTipBackground", "SurfaceRaised");
        Alias("ToolTipForeground", "TextPrimary");
        Alias("ToolTipBorderBrush", "Border");
        Alias("TreeViewItemBackgroundSelected", "AccentSoft");
        Alias("TreeViewItemBackgroundSelectedPointerOver", "AccentMenu");
        Alias("TreeViewItemBackgroundPointerOver", "SurfaceHover");

        var variant = IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        app.RequestedThemeVariant = variant;
        if (app.Styles.OfType<FluentTheme>().FirstOrDefault() is { } fluent && fluent.Palettes.TryGetValue(variant, out var p))
        {
            p.Accent = accent;
            p.RegionColor = _colors["BgContent"];
            p.AltHigh = _colors["BgContent"];
            p.ChromeLow = _colors["BgPanel"];
            p.ChromeMediumLow = _colors["SurfaceCard"];
            p.ChromeMedium = _colors["SurfaceRaised"];
            p.ListLow = _colors["SurfaceHover"];
            p.ListMedium = _colors["Border"];
            p.BaseHigh = _colors["TextPrimary"];
        }

        Backdrop.ApplyAll(this);

        // Notify after the current input/binding pass.
        Dispatcher.UIThread.Post(() => Changed?.Invoke(), DispatcherPriority.Background);
    }
}
