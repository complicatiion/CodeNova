using CodeNova.Core.Settings;
using CodeNova.Platform;

namespace CodeNova.App.Services;

/// <summary>Process-wide services.</summary>
public static class AppHost
{
    public static AppSettings Settings { get; set; } = new();
    public static ThemeService Theme { get; set; } = null!;
    public static SingleInstance Instance { get; set; } = null!;
    public static WindowManager Windows { get; } = new();

    public static string Version =>
        typeof(AppHost).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0.0.0";

    public const string RepositoryUrl = "https://github.com/complicatiion/CodeNova";
    public const string WebsiteUrl = "https://sksdesign.de";

    /// <summary>Editor-related settings changed (font, tab size, word wrap …): open editors re-apply them.</summary>
    public static event Action? EditorSettingsChanged;

    public static void NotifyEditorSettingsChanged()
    {
        EditorSettingsChanged?.Invoke();
        Settings.Save();
    }
}
