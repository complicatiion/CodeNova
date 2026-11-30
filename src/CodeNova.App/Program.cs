using Avalonia;
using CodeNova.App.Services;
using CodeNova.Core.Settings;
using CodeNova.Platform;

namespace CodeNova.App;

internal static class Program
{
    internal static string[] StartArgs { get; private set; } = [];

    [STAThread]
    public static int Main(string[] args)
    {
        // Relative paths ("codenova .") belong to the caller's working directory – resolve them before they are
        // handed to a running instance that has another one.
        // "--goto file:line:col" (Godot external editor, scripts): resolve only the path part.
        var resolved = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--goto" && i + 1 < args.Length)
            {
                var (path, line, col) = CodeNova.Core.Tasks.Locations.ParseGoto(args[++i]);
                resolved.Add("--goto");
                resolved.Add($"{ResolveArg(path)}:{line}:{col}");
                continue;
            }

            resolved.Add(ResolveArg(args[i]));
        }

        args = [.. resolved];
        StartArgs = args;

        var settings = AppSettings.Load(AppPaths.SettingsFile);
        AppHost.Settings = settings;

        // Options chosen in the setup (e.g. "hide hints") are applied once per installation.
        if (SetupDefaults.Read() is { } setup && setup.Stamp != settings.SetupStamp)
        {
            if (setup.ShowHints is { } h) settings.ShowHints = h;
            if (setup.Transparency is { } t) settings.Transparency = t;
            if (setup.SystemAccent is { } a) settings.SystemAccent = a;
            // Checked in the setup = consent given there.
            if (setup.CheckForUpdates is { } u) settings.CheckForUpdates = u;
            settings.SetupStamp = setup.Stamp;
            settings.Save();
        }

        // One process per user: a second start hands its files and folders over and exits.
        var instance = new SingleInstance("CodeNova");
        if (settings.SingleInstance && !args.Contains("--new-instance") && instance.TryForward(args))
        {
            instance.Dispose();
            return 0;
        }

        AppHost.Instance = instance;
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnLastWindowClose);
        }
        finally
        {
            instance.Dispose();
        }
    }

    private static string ResolveArg(string arg)
    {
        if (arg.StartsWith("--", StringComparison.Ordinal)) return arg;
        try
        {
            return Path.GetFullPath(arg.Trim('"'));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return arg;
        }
    }

    // Also used by the Avalonia designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
