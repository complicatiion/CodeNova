using Microsoft.Win32;

namespace CodeNova.Platform;

/// <summary>Start values chosen in the setup (Software\CodeNova\Setup); applied once per installation.</summary>
public sealed record SetupChoices(string Stamp, bool? ShowHints, bool? Transparency, bool? CheckForUpdates, bool? SystemAccent);

public static class SetupDefaults
{
    public static SetupChoices? Read()
    {
        if (!OperatingSystem.IsWindows()) return null;
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = root.OpenSubKey(@"Software\CodeNova\Setup");
                if (key?.GetValue("Stamp") is not string stamp) continue;
                bool? Flag(string name) => key.GetValue(name) is int i ? i != 0 : null;
                return new SetupChoices(stamp, Flag("ShowHints"), Flag("Transparency"), Flag("CheckForUpdates"), Flag("SystemAccent"));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
            }
        }

        return null;
    }
}
