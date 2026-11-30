using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CodeNova.App.Localization;
using CodeNova.App.Services;

namespace CodeNova.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = AppHost.Settings;
            Loc.Apply(settings.Language);
            AppHost.Theme = new ThemeService(settings);
            AppHost.Theme.Apply();

            desktop.Exit += (_, _) =>
            {
                LivePreview.StopAll();
                Recovery.Clear();
                LspManager.StopAll();
                ViewModels.UnityLog.Stop();
                settings.Save();
            };

            // Errors are logged and reported instead of closing CodeNova; unsaved work is kept for recovery.
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += CrashLog.OnUiException;
            // Middle mouse button: browser-style auto scroll everywhere.
            CodeNova.App.Controls.AutoScroll.Install();
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                CrashLog.Write(e.Exception, "task");
                e.SetObserved();
            };
            AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write(e.ExceptionObject as Exception, "fatal");

            var recovered = Recovery.Pending();
            var first = AppHost.Windows.OpenStartup(Program.StartArgs);
            if (recovered is not null)
                Avalonia.Threading.DispatcherTimer.RunOnce(() => _ = first.ViewModel.RestoreRecoveryAsync(recovered), TimeSpan.FromSeconds(1));
            Recovery.Start();
            desktop.MainWindow = first;
            // Opt-in update check, a few seconds after start so it never slows the start down.
            Avalonia.Threading.DispatcherTimer.RunOnce(() => _ = UpdateService.CheckOnStartupAsync(t => (AppHost.Windows.Active ?? first).ViewModel.ShowNotice(t)),
                TimeSpan.FromSeconds(5));

            // Files and folders from a second start ("Open with CodeNova", "codenova file.txt").
            AppHost.Instance.ArgumentsReceived += args => Dispatcher.UIThread.Post(() => AppHost.Windows.HandleForwarded(args));
            AppHost.Instance.StartListening();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
