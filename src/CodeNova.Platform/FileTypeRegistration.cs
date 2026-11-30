using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CodeNova.Platform;

/// <summary>
/// Registers CodeNova for file types per user (HKCU, no admin rights):
/// <list type="bullet">
/// <item>a ProgID per group (CodeNova.Web …) with icon and open command,</item>
/// <item>the ProgID in each extension's OpenWithProgids ("Open with" list),</item>
/// <item>Capabilities + RegisteredApplications, so CodeNova shows up in Windows Settings → Default apps,</item>
/// <item>the extension's default only when it has no handler at all (Windows protects existing choices – the user
/// picks CodeNova as default in the Settings app; <see cref="OpenDefaultAppsSettings"/>).</item>
/// </list>
/// The setup writes the same keys (HKCU or HKLM).
/// </summary>
public static partial class FileTypeRegistration
{
    public const string AppKey = @"Software\CodeNova";
    private const string Capabilities = AppKey + @"\Capabilities";
    private const string DefaultsKey = AppKey + @"\FileTypeDefaults";
    private const string Classes = @"Software\Classes\";

    public static bool IsSupported => OperatingSystem.IsWindows();

    /// <summary>True when the group's ProgID exists for this user or all users.</summary>
    public static bool IsRegistered(string progId)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var user = Registry.CurrentUser.OpenSubKey(Classes + progId);
            using var machine = Registry.LocalMachine.OpenSubKey(Classes + progId);
            return user is not null || machine is not null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    /// <param name="exe">Full path of CodeNova.exe.</param>
    /// <param name="progId">ProgID of the group.</param>
    /// <param name="typeName">Shown in Explorer's "Type" column, e.g. "Web file (CodeNova)".</param>
    public static void Register(string exe, string progId, string typeName, IEnumerable<string> extensions, string appDescription)
    {
        if (!OperatingSystem.IsWindows()) return;
        var hkcu = Registry.CurrentUser;
        using (var prog = hkcu.CreateSubKey(Classes + progId))
        {
            prog.SetValue("", typeName);
            using (var icon = prog.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{exe}\",0");
            using var cmd = prog.CreateSubKey(@"shell\open\command");
            cmd.SetValue("", $"\"{exe}\" \"%1\"");
        }

        using (var caps = hkcu.CreateSubKey(Capabilities))
        {
            caps.SetValue("ApplicationName", "CodeNova");
            caps.SetValue("ApplicationDescription", appDescription);
        }

        using (var registered = hkcu.CreateSubKey(@"Software\RegisteredApplications")) registered.SetValue("CodeNova", Capabilities);
        using (var app = hkcu.CreateSubKey(Classes + @"Applications\CodeNova.exe\shell\open\command")) app.SetValue("", $"\"{exe}\" \"%1\"");

        using var assoc = hkcu.CreateSubKey(Capabilities + @"\FileAssociations");
        using var defaults = hkcu.CreateSubKey(DefaultsKey);
        foreach (var ext in extensions)
        {
            assoc.SetValue(ext, progId);
            using (var owp = hkcu.CreateSubKey(Classes + ext + @"\OpenWithProgids")) owp.SetValue(progId, "");
            // Default only for extensions nobody handles (never overrides a choice of the user or another app).
            if (!HasHandler(ext))
            {
                using var extKey = hkcu.CreateSubKey(Classes + ext);
                extKey.SetValue("", progId);
                defaults.SetValue(ext, progId);
            }
        }

        NotifyShell();
    }

    public static void Unregister(string progId, IEnumerable<string> extensions)
    {
        if (!OperatingSystem.IsWindows()) return;
        var hkcu = Registry.CurrentUser;
        try
        {
            using var defaults = hkcu.OpenSubKey(DefaultsKey, true);
            using var assoc = hkcu.OpenSubKey(Capabilities + @"\FileAssociations", true);
            foreach (var ext in extensions)
            {
                using (var owp = hkcu.OpenSubKey(Classes + ext + @"\OpenWithProgids", true)) owp?.DeleteValue(progId, false);
                assoc?.DeleteValue(ext, false);
                // Reset the default only if we set it and it still points to us.
                if (defaults?.GetValue(ext) as string == progId)
                {
                    using var extKey = hkcu.OpenSubKey(Classes + ext, true);
                    if (extKey?.GetValue("") as string == progId) extKey.DeleteValue("", false);
                    defaults.DeleteValue(ext, false);
                }
            }

            hkcu.DeleteSubKeyTree(Classes + progId, false);

            // Nothing left: CodeNova leaves the Default apps list.
            if (assoc is null || assoc.ValueCount == 0)
            {
                using var registered = hkcu.OpenSubKey(@"Software\RegisteredApplications", true);
                registered?.DeleteValue("CodeNova", false);
                hkcu.DeleteSubKeyTree(Capabilities, false);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
        }

        NotifyShell();
    }

    /// <summary>True when the extension already has a default ProgID (for this user or the machine).</summary>
    private static bool HasHandler(string ext)
    {
        if (!OperatingSystem.IsWindows()) return true;
        try
        {
            using var root = Registry.ClassesRoot.OpenSubKey(ext);
            if (root?.GetValue("") is string { Length: > 0 } progId && !progId.StartsWith("CodeNova.", StringComparison.Ordinal)) return true;
            using var choice = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{ext}\UserChoice");
            return choice?.GetValue("ProgId") is string { Length: > 0 };
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return true;
        }
    }

    /// <summary>Windows Settings → Default apps, filtered to CodeNova where supported (Windows 11).</summary>
    public static void OpenDefaultAppsSettings()
    {
        if (!Shell.Open("ms-settings:defaultapps?registeredAppUser=CodeNova")) Shell.Open("ms-settings:defaultapps");
    }

    private static void NotifyShell()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
