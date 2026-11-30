using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using CodeNova.App.Localization;
using CodeNova.App.ViewModels;

namespace CodeNova.App.Views;

/// <summary>
/// Hosts the system web view (WebView2 on Windows) for a preview tab. The native view is created when the tab is shown
/// and destroyed when it is hidden or moved (native controls do not survive re-parenting); the page reloads then.
/// </summary>
public partial class PreviewView : UserControl, IDisposable
{
    private readonly PreviewTabViewModel? _vm;
    private NativeWebView? _web;

    public PreviewView() => InitializeComponent();

    public PreviewView(PreviewTabViewModel vm) : this()
    {
        _vm = vm;
        DataContext = vm;
        vm.ReloadRequested += OnReload;
        vm.NavigateRequested += OnNavigate;
        vm.PropertyChanged += OnVmChanged;
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(Create, DispatcherPriority.Loaded);
        DetachedFromVisualTree += (_, _) => Destroy();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PreviewTabViewModel.DeviceWidth)) ApplyWidth();
    }

    private void ApplyWidth()
    {
        if (_vm is null) return;
        if (_vm.DeviceWidth > 0)
        {
            Frame.Width = _vm.DeviceWidth;
            Frame.HorizontalAlignment = HorizontalAlignment.Center;
            Frame.BorderThickness = new Thickness(1, 0);
        }
        else
        {
            Frame.Width = double.NaN;
            Frame.HorizontalAlignment = HorizontalAlignment.Stretch;
            Frame.BorderThickness = new Thickness(0);
        }
    }

    private void Create()
    {
        if (_vm is null || _web is not null || VisualRoot is null) return;
        ApplyWidth();
        try
        {
            var web = new NativeWebView();
            web.NavigationCompleted += (_, e) =>
            {
                if (e.Request is { } uri && e.IsSuccess) _vm.CurrentUrl = uri;
            };
            web.NewWindowRequested += (_, e) =>
            {
                // target=_blank stays in the preview
                if (e.Request is null) return;
                e.Handled = true;
                web.Navigate(e.Request);
            };
            Frame.Child = web;
            _web = web;
            web.Source = _vm.CurrentUrl;
            Unavailable.IsVisible = false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // No WebView2 runtime (or no embedding possible): offer the default browser – live reload works there too.
            Frame.Child = null;
            _web = null;
            UnavailableText.Text = Loc.T("Preview.NoWebViewText") + "\n\n" + ex.Message;
            Unavailable.IsVisible = true;
        }
    }

    private void Destroy()
    {
        if (_web is null) return;
        Frame.Child = null;
        _web = null;
    }

    private void OnReload()
    {
        if (_web is not null) _web.Refresh();
        else if (_vm is not null) LivePreviewReload(_vm);
    }

    private static void LivePreviewReload(PreviewTabViewModel vm)
    {
        if (vm.Server is { } server) Services.LivePreview.Reload(server);
    }

    private void OnNavigate(Uri uri)
    {
        if (_vm is null) return;
        _vm.CurrentUrl = uri;
        _web?.Navigate(uri);
    }

    public void Dispose()
    {
        if (_vm is not null)
        {
            _vm.ReloadRequested -= OnReload;
            _vm.NavigateRequested -= OnNavigate;
            _vm.PropertyChanged -= OnVmChanged;
        }

        Destroy();
    }
}
