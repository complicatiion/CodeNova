# Privacy

CodeNova is **local-first**:

- **No telemetry, no account, no cloud.** CodeNova sends no usage data anywhere.
- **No internet access** while editing. Only the links in *Help* and on the *About* page open your browser when you click them.
- **Live preview:** a small web server for the open folder runs on `127.0.0.1` with a random port – only programs on this computer can reach it, nothing is sent anywhere. It stops when CodeNova exits. Unsaved editor text is served only to that local preview.
- **No external resources in the app.** Fonts, icons, grammars and themes are part of the package.

## Data stored by CodeNova

| Location | Content |
| --- | --- |
| `settings.json` | interface and editor settings, window layout, recent files and folders, files and folders of the last session |
| `settings.json.broken` | only after a damaged settings file was found (copy for inspection) |

Folder: `%AppData%\CodeNova` (Windows; on other systems the configuration folder of the user); in portable mode the `data` folder next to `CodeNova.exe`.

The setup (and *Settings → Windows Explorer context menu*) writes registry entries for the context menu, "Open with" and optionally the `PATH` – they are removed when CodeNova is uninstalled. The uninstaller asks whether `settings.json` should be deleted as well.
