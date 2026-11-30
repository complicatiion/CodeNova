using System.Text.Json;
using Avalonia.Threading;
using CodeNova.App.ViewModels;
using CodeNova.Core.Settings;

namespace CodeNova.App.Services;

/// <summary>
/// Crash safety for unsaved work: every 30 s the text of changed documents is written to the "recovery" folder.
/// A clean exit deletes it; if CodeNova crashed, the next start brings those texts back (like hot exit).
/// </summary>
public static class Recovery
{
    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private static readonly Dictionary<DocumentModel, (object Version, string File)> Written = [];
    private const int MaxChars = 20_000_000;

    private static string Folder => Path.Combine(AppPaths.DataDirectory, "recovery");
    private static string IndexFile => Path.Combine(Folder, "recovery.json");

    public static void Start()
    {
        Timer.Tick += (_, _) => SaveNow();
        Timer.Start();
    }

    /// <summary>Writes changed documents (only those that changed since the last run).</summary>
    public static void SaveNow()
    {
        try
        {
            var docs = AppHost.Windows.All.SelectMany(w => w.ViewModel.AllTabs.OfType<EditorTabViewModel>()).Select(t => t.Document)
                .Distinct().Where(d => d.IsDirty && !d.IsReadOnly && d.Document.TextLength < MaxChars).ToList();
            foreach (var gone in Written.Keys.Except(docs).ToList())
            {
                TryDelete(Path.Combine(Folder, Written[gone].File));
                Written.Remove(gone);
            }

            if (docs.Count == 0)
            {
                TryDelete(IndexFile);
                return;
            }

            Directory.CreateDirectory(Folder);
            var list = new List<DocumentBackup>();
            foreach (var d in docs)
            {
                var version = (object?)d.Document.Version ?? d.Document.TextLength;
                if (!Written.TryGetValue(d, out var w) || !Equals(w.Version, version))
                {
                    var file = w.File ?? Guid.NewGuid().ToString("N") + ".txt";
                    File.WriteAllText(Path.Combine(Folder, file), d.Document.Text, new System.Text.UTF8Encoding(false));
                    Written[d] = (version, file);
                }

                list.Add(new DocumentBackup { Path = d.Path, File = Written[d].File, Encoding = d.Encoding.Id });
            }

            File.WriteAllText(IndexFile, JsonSerializer.Serialize(list));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Clean exit: nothing to recover.</summary>
    public static void Clear()
    {
        Timer.Stop();
        Written.Clear();
        try
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Documents left by a crash (null when the last exit was clean).</summary>
    public static List<DocumentBackup>? Pending()
    {
        try
        {
            if (!File.Exists(IndexFile)) return null;
            var list = JsonSerializer.Deserialize<List<DocumentBackup>>(File.ReadAllText(IndexFile));
            return list is { Count: > 0 } ? list : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static string FolderPath => Folder;

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Unhandled errors: written to logs/crash-*.txt; UI errors are reported instead of closing CodeNova.</summary>
public static class CrashLog
{
    private static int _shown;
    private static DateTime _windowStart = DateTime.UtcNow;

    public static string Folder => Path.Combine(AppPaths.DataDirectory, "logs");

    public static string? Write(Exception? ex, string kind)
    {
        if (ex is null) return null;
        try
        {
            Directory.CreateDirectory(Folder);
            var file = Path.Combine(Folder, $"crash-{DateTime.Now:yyyyMMdd-HHmmss}-{kind}.txt");
            File.WriteAllText(file, $"CodeNova {AppHost.Version}  {DateTime.Now:O}  {Environment.OSVersion}\n\n{ex}");
            // Keep the newest 20 logs.
            foreach (var old in new DirectoryInfo(Folder).GetFiles("crash-*.txt").OrderByDescending(f => f.CreationTimeUtc).Skip(20)) old.Delete();
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Error on the UI thread: log it, save unsaved work, tell the user once (no dialog storm).</summary>
    public static void OnUiException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var file = Write(e.Exception, "ui");
        Recovery.SaveNow();
        e.Handled = true;
        if (DateTime.UtcNow - _windowStart > TimeSpan.FromSeconds(30))
        {
            _windowStart = DateTime.UtcNow;
            _shown = 0;
        }

        if (++_shown > 2) return;
        var window = AppHost.Windows.Active ?? AppHost.Windows.All.FirstOrDefault();
        if (window is null) return;
        _ = Views.Dialogs.Info(window, Localization.Loc.T("Crash.Title"),
            Localization.Loc.F("Crash.Text", e.Exception.GetType().Name + ": " + e.Exception.Message, file ?? Folder));
    }
}
