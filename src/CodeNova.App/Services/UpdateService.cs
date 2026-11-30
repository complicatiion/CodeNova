using System.Net.Http;
using System.Net.Http.Headers;
using CodeNova.Core.Updates;

namespace CodeNova.App.Services;

/// <summary>
/// Update check against the latest GitHub release (tag = plain version, e.g. "0.0.8"). Opt-in only: nothing is sent
/// before the user switched "Check for updates" on and confirmed it; downloading always needs a click.
/// </summary>
public static class UpdateService
{
    private static HttpClient? _http;

    /// <summary>Latest release found by the last check (null = none found / not checked).</summary>
    public static ReleaseInfo? Latest { get; private set; }

    public static bool HasUpdate => Latest is not null && Latest.IsNewerThan(CurrentVersion);

    public static event Action? Changed;

    /// <summary>"0.0.8" (build metadata after '+' removed).</summary>
    public static string CurrentVersion => AppHost.Version.Split('+')[0];

    /// <summary>owner/repo from <see cref="AppHost.RepositoryUrl"/>.</summary>
    public static string Repository => new Uri(AppHost.RepositoryUrl).AbsolutePath.Trim('/');

    private static HttpClient Http
    {
        get
        {
            if (_http is not null) return _http;
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CodeNova", CurrentVersion));
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            return _http;
        }
    }

    /// <summary>Asks GitHub for the latest release. Throws on network errors (the caller shows them).</summary>
    public static async Task<ReleaseInfo?> CheckAsync(CancellationToken ct = default)
    {
        using var response = await Http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest", ct);
        AppHost.Settings.LastUpdateCheck = DateTime.UtcNow;
        AppHost.Settings.Save();
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            Latest = null;
            Changed?.Invoke();
            return null;
        }

        response.EnsureSuccessStatusCode();
        Latest = ReleaseInfo.Parse(await response.Content.ReadAsStringAsync(ct));
        Changed?.Invoke();
        return Latest;
    }

    /// <summary>On start (at most once a day, only when the user opted in): quiet check, note in the status bar.</summary>
    public static async Task CheckOnStartupAsync(Action<string> notice)
    {
        var s = AppHost.Settings;
        if (!s.CheckForUpdates || s.LastUpdateCheck is { } last && DateTime.UtcNow - last < TimeSpan.FromHours(20)) return;
        try
        {
            await CheckAsync();
            if (HasUpdate) notice(Localization.Loc.F("Update.Available", Latest!.Version.ToString(3)));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            // Offline: try again on the next start.
        }
    }

    public static string DownloadFolder
    {
        get
        {
            var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            return Directory.Exists(downloads) ? downloads : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }
    }

    /// <summary>Downloads an asset into the Downloads folder (".part" while running); returns the file path.</summary>
    public static async Task<string> DownloadAsync(ReleaseAsset asset, IProgress<double> progress, CancellationToken ct)
    {
        var target = Path.Combine(DownloadFolder, asset.Name);
        var part = target + ".part";
        using (var response = await Http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? asset.Size;
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            await using var output = File.Create(part);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (total > 0) progress.Report(done * 100.0 / total);
            }
        }

        File.Move(part, target, overwrite: true);
        return target;
    }
}
