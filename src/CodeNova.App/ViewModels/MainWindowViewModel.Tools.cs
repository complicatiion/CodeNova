using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CodeNova.App.Editor;
using CodeNova.App.Localization;
using CodeNova.App.Services;
using CodeNova.App.Views;
using CodeNova.Core.Tasks;
using CodeNova.Platform;
using CommunityToolkit.Mvvm.Input;

namespace CodeNova.App.ViewModels;

/// <summary>Terminal, tasks, problems, go to definition and the tools for web, Godot and Unity projects.</summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Opens a file and puts the caret on line/column (problems, output, definitions, --goto).</summary>
    public async Task OpenAtLineAsync(string path, int line, int column)
    {
        var tab = await OpenPathAsync(path);
        if (tab is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (tab.Editor is { } ed) EditorActions.GoToLine(ed.Editor, line, column);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Saves every modified file that has a path (before a task runs).</summary>
    public async Task SaveAllDirtyAsync()
    {
        foreach (var doc in AllTabs.OfType<EditorTabViewModel>().Select(t => t.Document).Distinct().Where(d => d.IsDirty && d.Path is not null).ToList())
        {
            var tab = AllTabs.OfType<EditorTabViewModel>().First(t => t.Document == doc);
            await SaveTabAsync(tab);
        }
    }

    // =====================================================================================
    // Editor intelligence

    [RelayCommand]
    private async Task GoToDefinition()
    {
        if (ActiveEditor?.Editor is { } e) await e.Assist.GoToDefinitionAsync(e.Editor.CaretOffset);
    }

    [RelayCommand]
    private async Task TriggerCompletion()
    {
        if (ActiveEditor?.Editor is { } e) await e.Assist.ShowCompletionAsync(null, explicitRequest: true);
    }

    /// <summary>F8: next problem of the active file (or of all files).</summary>
    [RelayCommand]
    private async Task NextProblem()
    {
        var all = Problems.All.ToList();
        if (all.Count == 0) return;
        var path = ActiveEditor?.Document.Path;
        var line = ActiveEditor?.Editor?.Editor.TextArea.Caret.Line ?? 0;
        var next = all.FirstOrDefault(p => path is not null && string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase) && p.Line > line)
                   ?? all.FirstOrDefault(p => path is null || !string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase))
                   ?? all[0];
        await OpenAtLineAsync(next.Path, next.Line, next.Column);
    }

    [RelayCommand]
    private void OpenUserSnippets()
    {
        var id = ActiveEditor?.Document.Language.Id ?? "plaintext";
        try
        {
            _ = OpenPathAsync(SnippetStore.UserFileFor(id));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ = Dialogs.Info(Window!, Loc.T("Open.ErrorTitle"), ex.Message);
        }
    }

    [RelayCommand]
    private void RestartLanguageServers() => LspManager.RestartAll();

    [RelayCommand]
    private void ShowServerLog() => Panel.ShowChannel(OutputLog.LanguageServers);

    // =====================================================================================
    // Terminal and tasks

    [RelayCommand]
    private void NewTerminal() => Panel.StartTerminal();

    [RelayCommand]
    private async Task NewTerminalWith()
    {
        if (Window is null) return;
        var shell = await Dialogs.Pick(Window, Loc.T("Terminal.PickShell"), Loc.T("Terminal.PickShellHint"), Panel.Shells, s => s.Name, s => s.Executable, _ => "terminal");
        if (shell is not null) Panel.StartTerminal(shell);
    }

    private async Task<bool> NeedFolderAsync()
    {
        if (Explorer.RootPath is not null) return true;
        await Dialogs.Info(Window!, Loc.T("Tasks.NoFolderTitle"), Loc.T("Tasks.NoFolder"));
        return false;
    }

    [RelayCommand]
    private async Task RunTask()
    {
        if (Window is null || !await NeedFolderAsync()) return;
        var tasks = Tasks.Load();
        if (tasks.Count == 0)
        {
            if (await Dialogs.Confirm(Window, Loc.T("Tasks.NoneTitle"), Loc.T("Tasks.None"), Loc.T("Tasks.Configure"), "list-checks")) await ConfigureTasks();
            return;
        }

        var pick = await Dialogs.Pick(Window, Loc.T("Tasks.Pick"), Loc.T("Tasks.PickHint"), tasks, t => t.Label, t => t.CommandLine,
            t => t.Group switch { "build" => "wrench", "run" => "play", "test" => "flask-conical", _ => "terminal" });
        if (pick is not null) await Tasks.RunAsync(pick);
    }

    /// <summary>Ctrl+Shift+B / F5: the default task of a group (build, run); asks when there is none.</summary>
    [RelayCommand]
    private async Task RunGroupTask(string? group)
    {
        if (Window is null || !await NeedFolderAsync()) return;
        var tasks = Tasks.Load();
        var task = TaskCatalog.DefaultFor(tasks, group ?? "build");
        if (task is null)
        {
            await RunTask();
            return;
        }

        await Tasks.RunAsync(task);
    }

    [RelayCommand]
    private void StopTasks() => Tasks.StopAll();

    [RelayCommand]
    private async Task ConfigureTasks()
    {
        if (!await NeedFolderAsync() || Explorer.RootPath is not { } root) return;
        var path = Path.Combine(root, TaskCatalog.TasksFile);
        try
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(path, TaskCatalog.Template);
                Explorer.RefreshFor(path);
            }

            await OpenPathAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Dialogs.Info(Window!, Loc.T("Open.ErrorTitle"), ex.Message);
        }
    }

    /// <summary>Runs the active file's folder in a terminal: "npm run dev", "python file.py" … typed into a new terminal.</summary>
    [RelayCommand]
    private void RunActiveFile()
    {
        if (ActiveEditor?.Document.Path is not { } path) return;
        var q = path.Contains(' ') ? "\"" + path + "\"" : path;
        var line = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".py" => "python " + q,
            ".js" or ".mjs" or ".cjs" => "node " + q,
            ".ts" => "npx tsx " + q,
            ".ps1" => (OperatingSystem.IsWindows() ? "& " : "pwsh ") + q,
            ".sh" => "bash " + q,
            ".bat" or ".cmd" => q,
            ".php" => "php " + q,
            ".rb" => "ruby " + q,
            ".go" => "go run " + q,
            ".cs" => "dotnet run " + q,
            _ => null
        };
        if (line is null) return;
        var t = Panel.ActiveTerminal is { IsEnded: false } active ? active : Panel.StartTerminal();
        Panel.ShowTerminal();
        t.SendLine(line);
    }

    // =====================================================================================
    // Web

    /// <summary>Creates index.html, css/style.css and js/main.js with Bootstrap 5 (CDN) in a chosen folder and opens it.</summary>
    [RelayCommand]
    private async Task NewBootstrapProject()
    {
        if (Window is null) return;
        var folders = await Window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Loc.T("Web.NewBootstrapTitle"), AllowMultiple = false });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } dir) return;
        var index = Path.Combine(dir, "index.html");
        if (File.Exists(index) && !await Dialogs.Confirm(Window, Loc.T("Web.NewBootstrapTitle"), Loc.T("Web.Overwrite"), Loc.T("Save.Overwrite"), "triangle-alert", danger: true))
            return;
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "css"));
            Directory.CreateDirectory(Path.Combine(dir, "js"));
            await File.WriteAllTextAsync(index, WebTemplates.BootstrapIndex(Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar))));
            var css = Path.Combine(dir, "css", "style.css");
            if (!File.Exists(css)) await File.WriteAllTextAsync(css, WebTemplates.StyleCss);
            var js = Path.Combine(dir, "js", "main.js");
            if (!File.Exists(js)) await File.WriteAllTextAsync(js, WebTemplates.MainJs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Dialogs.Info(Window, Loc.T("Open.ErrorTitle"), ex.Message);
            return;
        }

        OpenFolder(dir);
        await OpenPathAsync(index);
        OpenPreview();
    }

    /// <summary>Lets the preview of the workspace folder show an external host (WEBit, XAMPP, Laragon …) instead of the built-in server.</summary>
    [RelayCommand]
    private async Task SetPreviewHost()
    {
        if (Window is null) return;
        var root = LivePreview.RootFor(ActiveEditor?.Document.Path, Explorer.RootPath);
        var current = AppHost.Settings.PreviewHosts.GetValueOrDefault(root, "");
        var url = await Dialogs.Input(Window, Loc.T("Web.HostTitle"), Loc.F("Web.HostLabel", root), current, Loc.T("Save"), "globe");
        if (url is null) return;
        url = url.Trim();
        if (url.Length == 0) AppHost.Settings.PreviewHosts.Remove(root);
        else if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https") AppHost.Settings.PreviewHosts[root] = url;
        else
        {
            await Dialogs.Info(Window, Loc.T("Web.HostTitle"), Loc.T("Web.HostInvalid"));
            return;
        }

        AppHost.Settings.Save();
    }

    // =====================================================================================
    // Godot

    private string GodotExecutable => string.IsNullOrWhiteSpace(AppHost.Settings.GodotPath) ? "godot" : AppHost.Settings.GodotPath;

    /// <summary>Folder with project.godot: the workspace or above the active file.</summary>
    private string? GodotRoot()
    {
        foreach (var start in new[] { ActiveEditor?.Document.Path is { } p ? Path.GetDirectoryName(p) : null, Explorer.RootPath })
        {
            for (var dir = start; dir is not null; dir = Path.GetDirectoryName(dir))
            {
                if (File.Exists(Path.Combine(dir, "project.godot"))) return dir;
            }
        }

        return null;
    }

    [RelayCommand]
    private async Task OpenInGodot()
    {
        if (GodotRoot() is not { } root)
        {
            await Dialogs.Info(Window!, Loc.T("Godot.Title"), Loc.T("Godot.NoProject"));
            return;
        }

        StartDetached(GodotExecutable, ["--editor", "--path", root], root);
    }

    [RelayCommand]
    private async Task RunGodotProject()
    {
        if (GodotRoot() is not { } root)
        {
            await Dialogs.Info(Window!, Loc.T("Godot.Title"), Loc.T("Godot.NoProject"));
            return;
        }

        await Tasks.RunAsync(new TaskSpec("Godot: run project", GodotExecutable, ["--path", root], root, "run", "godot", true));
    }

    /// <summary>How to make CodeNova Godot's external editor (double click on a script, errors → line).</summary>
    [RelayCommand]
    private async Task GodotSetup() =>
        await Dialogs.Info(Window!, Loc.T("Godot.Title"), Loc.F("Godot.Setup", AppPaths.ExecutablePath, AppHost.Settings.GodotLspPort));

    private void StartDetached(string exe, IReadOnlyList<string> args, string cwd)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo { FileName = exe, UseShellExecute = false, WorkingDirectory = cwd };
            foreach (var a in args) psi.ArgumentList.Add(a);
            System.Diagnostics.Process.Start(psi)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _ = Dialogs.Info(Window!, Loc.T("Godot.Title"), Loc.F("Godot.NotFound", exe, ex.Message));
        }
    }

    // =====================================================================================
    // Unity

    [RelayCommand]
    private void FollowUnityLog()
    {
        if (UnityLog.IsFollowing)
        {
            UnityLog.Stop();
            OutputLog.Channel("unity", "Unity Editor.log").Append(Loc.T("Unity.Stopped"));
            return;
        }

        var channel = UnityLog.Follow(Explorer.RootPath);
        Panel.ShowChannel(channel);
    }
}

/// <summary>Files of the "New Bootstrap project" command.</summary>
public static class WebTemplates
{
    public static string BootstrapIndex(string title) => $$"""
        <!DOCTYPE html>
        <html lang="en" data-bs-theme="light">
        <head>
          <meta charset="UTF-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <title>{{System.Net.WebUtility.HtmlEncode(title)}}</title>
          <link href="https://cdn.jsdelivr.net/npm/bootstrap@5.3.8/dist/css/bootstrap.min.css" rel="stylesheet">
          <link href="css/style.css" rel="stylesheet">
        </head>
        <body>
          <nav class="navbar navbar-expand-lg bg-body-tertiary">
            <div class="container">
              <a class="navbar-brand" href="#">{{System.Net.WebUtility.HtmlEncode(title)}}</a>
            </div>
          </nav>

          <main class="container py-5">
            <div class="row g-4 align-items-center">
              <div class="col-lg-7">
                <h1 class="display-5 fw-bold">Hello, Bootstrap!</h1>
                <p class="lead">Edit <code>index.html</code> – the preview follows while you type.</p>
                <button type="button" class="btn btn-primary btn-lg" id="hello">Click me</button>
              </div>
            </div>
          </main>

          <script src="https://cdn.jsdelivr.net/npm/bootstrap@5.3.8/dist/js/bootstrap.bundle.min.js"></script>
          <script src="js/main.js"></script>
        </body>
        </html>

        """;

    public const string StyleCss = """
        /* Your styles – loaded after Bootstrap */
        :root {
          --brand: #0891b2;
        }

        """;

    public const string MainJs = """
        document.getElementById('hello')?.addEventListener('click', () => {
          alert('It works!');
        });

        """;
}
