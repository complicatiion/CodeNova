using Avalonia.Controls;
using CodeNova.Platform;

namespace CodeNova.App.Services;

/// <summary>Native title bar in the theme colors (Windows 10 dark flag, Windows 11 caption colors).</summary>
public static class WindowChrome
{
    public static void Apply(Window window)
    {
        Color(window);
        void OnTheme() => Color(window);
        AppHost.Theme.Changed += OnTheme;
        window.Closed += (_, _) => AppHost.Theme.Changed -= OnTheme;
    }

    private static void Color(Window window)
    {
        if (!OperatingSystem.IsWindows() || window.TryGetPlatformHandle()?.Handle is not { } hwnd) return;
        var caption = AppHost.Theme.ColorOf("BgWindow");
        var text = AppHost.Theme.ColorOf("TextPrimary");
        DwmTitleBar.Apply(hwnd, (caption.R << 16) | (caption.G << 8) | caption.B, (text.R << 16) | (text.G << 8) | text.B, AppHost.Theme.IsDark);
    }
}
