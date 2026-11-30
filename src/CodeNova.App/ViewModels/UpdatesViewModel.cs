using CodeNova.App.Localization;
using CodeNova.App.Services;
using CodeNova.App.Views;
using CodeNova.Core.Settings;
using CodeNova.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CodeNova.App.ViewModels;

/// <summary>Update card on the About page: opt-in check of the latest GitHub release, download on click only.</summary>
public sealed partial class UpdatesViewModel : ObservableObject, IDisposable
{
    private readonly AppSettings _s = AppHost.Settings;

    public UpdatesViewModel()
    {
        UpdateService.Changed += OnUpdateChanged;
        OnUpdateChanged();
    }

    public void Dispose()
    {
        UpdateService.Changed -= OnUpdateChanged;
        _downloadCts?.Cancel();
    }

    private void Save() => _s.Save();


    public string CurrentVersion => UpdateService.CurrentVersion;

    /// <summary>Switching on asks once for consent; nothing is sent to GitHub before that.</summary>
    public bool CheckForUpdates
    {
        get => _s.CheckForUpdates;
        set
        {
            if (value == _s.CheckForUpdates) return;
            if (!value)
            {
                _s.CheckForUpdates = false;
                Save();
                OnPropertyChanged();
                return;
            }

            _ = AskUpdateConsentAsync();
        }
    }

    private async Task AskUpdateConsentAsync()
    {
        var window = AppHost.Windows.Active ?? AppHost.Windows.All.FirstOrDefault();
        var ok = window is not null && await Dialogs.Confirm(window, Loc.T("Update.ConsentTitle"), Loc.F("Update.ConsentText", UpdateService.Repository), Loc.T("Update.ConsentYes"), "shield-check");
        _s.CheckForUpdates = ok;
        Save();
        OnPropertyChanged(nameof(CheckForUpdates));
        if (ok) await CheckUpdates();
    }

    [ObservableProperty] private string _updateStatus = "";
    [ObservableProperty] private string _latestVersion = "";
    [ObservableProperty] private string _releaseNotes = "";
    [ObservableProperty] private bool _hasUpdate;
    [ObservableProperty] private bool _isCheckingUpdate;
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private double _downloadProgress;
    [ObservableProperty] private string? _downloadedFile;
    [ObservableProperty] private bool _hasDownload;

    private CancellationTokenSource? _downloadCts;

    private void OnUpdateChanged()
    {
        var latest = UpdateService.Latest;
        HasUpdate = UpdateService.HasUpdate;
        LatestVersion = latest?.Version.ToString(3) ?? "";
        ReleaseNotes = latest?.Notes.Trim() ?? "";
        if (latest is null) UpdateStatus = _s.LastUpdateCheck is null ? "" : Loc.T("Update.NoRelease");
        else UpdateStatus = HasUpdate ? Loc.F("Update.Available", LatestVersion) : Loc.F("Update.UpToDate", CurrentVersion);
    }

    [RelayCommand]
    private async Task CheckUpdates()
    {
        if (!_s.CheckForUpdates) return;
        IsCheckingUpdate = true;
        UpdateStatus = Loc.T("Update.Checking");
        try
        {
            await UpdateService.CheckAsync();
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or IOException)
        {
            UpdateStatus = Loc.F("Update.Error", ex.Message);
        }
        finally
        {
            IsCheckingUpdate = false;
        }
    }

    /// <summary>Downloads the setup of the latest release into the Downloads folder (only on this click).</summary>
    [RelayCommand]
    private async Task DownloadUpdate()
    {
        if (UpdateService.Latest is not { } latest) return;
        if (latest.PreferredAsset is not { } asset)
        {
            Shell.OpenWebUrl(latest.PageUrl);
            return;
        }

        IsDownloading = true;
        DownloadProgress = 0;
        _downloadCts = new CancellationTokenSource();
        try
        {
            DownloadedFile = await UpdateService.DownloadAsync(asset, new Progress<double>(p => DownloadProgress = p), _downloadCts.Token);
            HasDownload = true;
            UpdateStatus = Loc.F("Update.Downloaded", Path.GetFileName(DownloadedFile));
        }
        catch (OperationCanceledException)
        {
            UpdateStatus = Loc.T("Update.Cancelled");
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or IOException or UnauthorizedAccessException)
        {
            UpdateStatus = Loc.F("Update.Error", ex.Message);
        }
        finally
        {
            IsDownloading = false;
        }
    }

    [RelayCommand]
    private void CancelDownload() => _downloadCts?.Cancel();

    /// <summary>Starts the downloaded setup (it closes CodeNova itself, see the setup's CloseApplications).</summary>
    [RelayCommand]
    private void RunInstaller()
    {
        if (DownloadedFile is { } f && File.Exists(f)) Shell.Open(f);
    }

    [RelayCommand]
    private void ShowDownload()
    {
        if (DownloadedFile is { } f && File.Exists(f)) Shell.Reveal(f);
    }

    [RelayCommand]
    private void OpenReleasePage() => Shell.OpenWebUrl(UpdateService.Latest?.PageUrl is { Length: > 0 } u ? u : AppHost.RepositoryUrl + "/releases");

}
