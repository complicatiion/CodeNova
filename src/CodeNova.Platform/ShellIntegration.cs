using Microsoft.Win32;

namespace CodeNova.Platform;

/// <summary>
/// Classic Explorer context menu (Windows 11: "Show more options"): "Edit with CodeNova" for files, "Open folder with
/// CodeNova" for folders and the folder background. Per user under HKCU, no admin rights. The setup may write the same
/// keys for all users (HKLM); switching off then hides them for this user with "LegacyDisable".
/// </summary>
public static class ShellIntegration
{
    private const string KeyName = "CodeNova";
    private static readonly string[] Roots = [@"Software\Classes\*\shell", @"Software\Classes\Directory\shell", @"Software\Classes\Directory\Background\shell"];

    public static bool IsSupported => OperatingSystem.IsWindows();

    /// <summary>True when the file entry is visible for this user (own entry or an all-users entry not hidden).</summary>
    public static bool IsRegistered()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var user = Registry.CurrentUser.OpenSubKey(Roots[0] + "\\" + KeyName);
            if (user?.GetValue("LegacyDisable") is not null) return false;
            if (user?.OpenSubKey("command") is { } cmd)
            {
                cmd.Dispose();
                return true;
            }

            using var machine = Registry.LocalMachine.OpenSubKey(Roots[0] + "\\" + KeyName);
            return machine is not null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    /// <param name="exe">Full path of CodeNova.exe.</param>
    /// <param name="fileText">Menu text for files.</param>
    /// <param name="folderText">Menu text for folders.</param>
    public static void Register(string exe, string fileText, string folderText)
    {
        if (!OperatingSystem.IsWindows()) return;
        Write(Roots[0], fileText, $"\"{exe}\" \"%1\"", exe);
        Write(Roots[1], folderText, $"\"{exe}\" \"%V\"", exe);
        Write(Roots[2], folderText, $"\"{exe}\" \"%V\"", exe);
    }

    /// <summary>Removes this user's entries; all-users entries of the setup are hidden instead.</summary>
    public static void Unregister()
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (var root in Roots)
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(root + "\\" + KeyName, false);
                using var machine = Registry.LocalMachine.OpenSubKey(root + "\\" + KeyName);
                if (machine is null) continue;
                using var hide = Registry.CurrentUser.CreateSubKey(root + "\\" + KeyName);
                hide.SetValue("LegacyDisable", "");
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
            }
        }
    }

    private static void Write(string root, string text, string command, string exe)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(root + "\\" + KeyName);
        key.DeleteValue("LegacyDisable", false);
        key.SetValue("", text);
        key.SetValue("Icon", $"\"{exe}\",0");
        using var cmd = key.CreateSubKey("command");
        cmd.SetValue("", command);
    }
}
