# Dependencies

| Package | Version | License | Project | Purpose |
| --- | --- | --- | --- | --- |
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Fonts.Inter | 12.1.2 | MIT | CodeNova.App | UI framework (pulls in SkiaSharp, HarfBuzzSharp, MicroCom.Runtime, Avalonia.Angle.Windows.Natives – BSD-3-Clause) |
| Avalonia.Controls.ColorPicker | 12.1.0 | MIT | CodeNova.App | accent color, color picker for color literals |
| Avalonia.Controls.WebView | 12.1.0 | MIT | CodeNova.App | live preview (hosts the system web view – WebView2 on Windows, not shipped) |
| Avalonia.AvaloniaEdit | 12.0.0 | MIT | CodeNova.App | editor engine |
| AvaloniaEdit.TextMate | 12.0.0 | MIT | CodeNova.App | TextMate highlighting for AvaloniaEdit |
| TextMateSharp, TextMateSharp.Grammars | 2.0.5 | MIT (grammars: VS Code, MIT unless stated otherwise; Oniguruma BSD-2-Clause) | CodeNova.App | TextMate engine, bundled grammars and themes |
| CommunityToolkit.Mvvm | 8.4.0 | MIT | CodeNova.App | MVVM source generators |
| xunit, xunit.runner.visualstudio, Microsoft.NET.Test.Sdk | 2.9.3 / 3.0.2 / 17.12.0 | Apache-2.0 / MIT | tests | unit tests (not shipped) |

No new NuGet package in 0.0.5: the LSP client (`Core/Lsp`), Emmet, snippets and task detection are CodeNova's own code (System.Text.Json, sockets, processes); the terminal emulator and ConPTY connection come from the Nexode project (same author, MIT).

**Data files shipped with the app**

| File | Source | License |
| --- | --- | --- |
| `Grammars/godot/*` (GDScript, GDResource, GDShader grammars and language configurations) | godot-vscode-plugin 2.7.1 | MIT |
| `Data/bootstrap-classes.txt` (class names only) | Bootstrap 5.3.9 `dist/css/bootstrap.css` | MIT |
| `Data/snippets/*.json` (Bootstrap, GDScript, Unity) | written for CodeNova | MIT |

**Language servers (not shipped, found at runtime):** vscode-langservers-extracted (MIT), typescript-language-server (Apache-2.0), csharp-ls (MIT), pyright (MIT), Godot editor (MIT).

Versions are managed centrally in `Directory.Packages.props`. Encodings (incl. Windows code pages via `CodePagesEncodingProvider`), regular expressions, JSON, named pipes, TCP sockets (preview server), the registry and the recycle bin (`Microsoft.VisualBasic.FileIO`) come from .NET itself.

**Version notes**

- The concept named Avalonia 11.x – CodeNova uses **Avalonia 12.1** like the other sksdesign projects; AvaloniaEdit and AvaloniaEdit.TextMate **12.0.0** are the matching Avalonia 12 releases (AvaloniaEdit 11.x only works with Avalonia 11).
- **Dock.Avalonia** (named in the concept) is **not** used: tabs, split view and tear-off windows are CodeNova's own (`EditorGroupView`, `WindowManager`) – lighter, styled like the rest of the app and without a second layout model. See [nfo/CONCEPT.md](nfo/CONCEPT.md).
- Before each release: check NuGet for updates and the license files of new versions; update `licenses/third-party`.
