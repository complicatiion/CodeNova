using Avalonia.Controls;
using CodeNova.App.Localization;
using CodeNova.App.Services;
using CodeNova.App.Views;
using CodeNova.Core.Web;
using CodeNova.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CodeNova.App.ViewModels;

/// <summary>Live preview tab: a page of the preview server in the system web view, with device widths and live edit.</summary>
public sealed partial class PreviewTabViewModel : TabViewModel
{
    private Avalonia.Threading.DispatcherTimer? _reloadTimer;

    /// <param name="server">Built-in live server, or null for an external host (WEBit, Apache …) that is reloaded on save.</param>
    public PreviewTabViewModel(LiveServer? server, string root, Uri start, Uri? externalHost = null)
    {
        Server = server;
        Root = root;
        _currentUrl = start;
        StartUrl = start;
        if (server is null)
        {
            ExternalHost = externalHost ?? new Uri(start.GetLeftPart(UriPartial.Authority) + "/");
            LivePreview.FileSaved += OnFileSaved;
        }
    }

    public LiveServer? Server { get; }

    /// <summary>Served folder.</summary>
    public string Root { get; }

    public Uri? ExternalHost { get; }

    public bool IsExternal => Server is null;

    // External host: no live script in the page – reload after files of the folder were saved.
    private void OnFileSaved(string path)
    {
        if (!Path.GetFullPath(path).StartsWith(Path.GetFullPath(Root), StringComparison.OrdinalIgnoreCase)) return;
        if (_reloadTimer is null)
        {
            _reloadTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _reloadTimer.Tick += (_, _) =>
            {
                _reloadTimer.Stop();
                ReloadRequested?.Invoke();
            };
        }

        _reloadTimer.Stop();
        _reloadTimer.Start();
    }

    public override void Close()
    {
        if (IsExternal) LivePreview.FileSaved -= OnFileSaved;
        _reloadTimer?.Stop();
        base.Close();
        // The server may now be unused.
        Avalonia.Threading.Dispatcher.UIThread.Post(LivePreview.StopIdle);
    }

    public Uri StartUrl { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Address))]
    private Uri _currentUrl;

    public string Address => CurrentUrl.ToString();

    /// <summary>Viewport width in device pixels; 0 = full width.</summary>
    [ObservableProperty]
    private int _deviceWidth;

    public bool LiveEdit
    {
        get => AppHost.Settings.PreviewWhileTyping;
        set
        {
            AppHost.Settings.PreviewWhileTyping = value;
            AppHost.Settings.Save();
            OnPropertyChanged();
        }
    }

    public override string Title => Loc.F("Preview.Title", PageName);

    public override string ToolTip => Address;

    public override string Icon => "globe";

    private string PageName
    {
        get
        {
            var name = Uri.UnescapeDataString(CurrentUrl.AbsolutePath.TrimEnd('/').Split('/').LastOrDefault() ?? "");
            return name.Length == 0 ? Path.GetFileName(Root.TrimEnd(Path.DirectorySeparatorChar)) : name;
        }
    }

    partial void OnCurrentUrlChanged(Uri value) => RaiseTitle();

    /// <summary>Raised for the view: reload / navigate the web view.</summary>
    public event Action? ReloadRequested;

    public event Action<Uri>? NavigateRequested;

    [RelayCommand]
    private void Reload() => ReloadRequested?.Invoke();

    [RelayCommand]
    private void Home() => NavigateRequested?.Invoke(StartUrl);

    [RelayCommand]
    private void OpenExternal() => Shell.OpenWebUrl(CurrentUrl.ToString());

    [RelayCommand]
    private void SetWidth(string? width) => DeviceWidth = int.TryParse(width, out var w) ? w : 0;

    /// <summary>Opens the page for a file of the served folder (used when following the active editor).</summary>
    public void ShowFile(string path)
    {
        var url = Server is not null ? Server.UrlFor(path) : LivePreview.ExternalUrlFor(ExternalHost!, Root, path);
        if (url is not null && url != CurrentUrl) NavigateRequested?.Invoke(url);
    }

    protected override Control CreateView() => new PreviewView(this);
}

/// <summary>Converters for the device-width chips of the preview toolbar.</summary>
public static class WidthIs
{
    public static readonly Avalonia.Data.Converters.FuncValueConverter<int, bool> Full = new(w => w <= 0);
    public static readonly Avalonia.Data.Converters.FuncValueConverter<int, bool> Tablet = new(w => w == 768);
    public static readonly Avalonia.Data.Converters.FuncValueConverter<int, bool> Phone = new(w => w == 390);
}
