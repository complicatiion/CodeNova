using System.Diagnostics;

namespace CodeNova.Platform;

/// <summary>Opens URLs, files and folders with the system handler; reveals files in the file manager.</summary>
public static class Shell
{
    public static bool Open(string target)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }
            else
            {
                Process.Start(new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { target }, UseShellExecute = false });
            }

            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Only http(s) URLs are opened.</summary>
    public static bool OpenWebUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && Open(uri.AbsoluteUri);

    /// <summary>Shows a file selected in Explorer / Finder; other systems open the containing folder.</summary>
    public static bool Reveal(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { File.Exists(path) ? "/select," + path : path }, UseShellExecute = false });
                return true;
            }

            if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-R", path }, UseShellExecute = false });
                return true;
            }

            return Open(Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? path);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Moves a file or folder to the recycle bin (Windows); deletes it on other systems.</summary>
    public static void Delete(string path)
    {
        var isDir = Directory.Exists(path);
        if (OperatingSystem.IsWindows())
        {
            if (isDir)
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            return;
        }

        if (isDir) Directory.Delete(path, true);
        else File.Delete(path);
    }

    public static bool UsesRecycleBin => OperatingSystem.IsWindows();
}
