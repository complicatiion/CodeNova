namespace CodeNova.App.Services;

/// <summary>Data folder: %AppData%\CodeNova (Windows), ~/.config/CodeNova, or "data" next to the app in portable mode.</summary>
public static class AppPaths
{
    public static string AppDirectory => AppContext.BaseDirectory;

    /// <summary>Portable mode: a file named <c>portable.mode</c> next to the program.</summary>
    public static bool IsPortable => File.Exists(Path.Combine(AppDirectory, "portable.mode"));

    public static string DataDirectory
    {
        get
        {
            var dir = IsPortable
                ? Path.Combine(AppDirectory, "data")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CodeNova");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    public static string LicensesDirectory => Path.Combine(AppDirectory, "licenses");

    public static string ExecutablePath => Environment.ProcessPath ?? Path.Combine(AppDirectory, OperatingSystem.IsWindows() ? "CodeNova.exe" : "CodeNova");
}
