# Licenses

## CodeNova

CodeNova is released under the **MIT License** – see [LICENSE.md](LICENSE.md).
Copyright © 2026 Sven Klocke (*sksdesign | complicatiion*).

| Document | Content |
| --- | --- |
| [LICENSE.md](LICENSE.md) | MIT License of CodeNova |
| [COPYRIGHT.md](COPYRIGHT.md) | Copyright and logo notes |
| [LEGAL-NOTICE.md](LEGAL-NOTICE.md) | Disclaimer and limitation of liability |
| [PRIVACY.md](PRIVACY.md) | Privacy notes (local-first, no telemetry) |

## Third-party components

Components shipped with CodeNova keep their own copyrights and licenses. Full license texts are in [third-party/](third-party/).

| Component | Version | License | Shipped as | File |
| --- | --- | --- | --- | --- |
| .NET Runtime | 10.0 | MIT | self-contained runtime | [third-party/DOTNET.md](third-party/DOTNET.md) |
| Avalonia UI (incl. Fluent theme, color picker, WebView, Inter font package) | 12.1.2 / 12.1.0 | MIT | library | [third-party/AVALONIA.md](third-party/AVALONIA.md) |
| AvaloniaEdit | 12.0.0 | MIT | library (editor engine) | [third-party/AVALONIAEDIT.md](third-party/AVALONIAEDIT.md) |
| TextMateSharp, TextMateSharp.Grammars, AvaloniaEdit.TextMate (incl. VS Code grammars and themes) | 2.0.5 / 12.0.0 | MIT | library + grammar resources | [third-party/TEXTMATESHARP.md](third-party/TEXTMATESHARP.md) |
| Oniguruma (via TextMateSharp) | 6.x | BSD-2-Clause | native library | [third-party/ONIGURUMA.md](third-party/ONIGURUMA.md) |
| ANGLE (via Avalonia, Windows only) | 2.1 | BSD-3-Clause | native library | [third-party/ANGLE.md](third-party/ANGLE.md) |
| SkiaSharp / HarfBuzzSharp (via Avalonia) | 3.119 / 8.3 | MIT (+ Skia BSD-3-Clause, HarfBuzz MIT-style) | native libraries | [third-party/SKIASHARP.md](third-party/SKIASHARP.md) |
| CommunityToolkit.Mvvm | 8.4.0 | MIT | library | [third-party/COMMUNITYTOOLKIT-MVVM.md](third-party/COMMUNITYTOOLKIT-MVVM.md) |
| Lucide icons | 0.460.0 | ISC | vector icons in the UI | [third-party/LUCIDE.md](third-party/LUCIDE.md) |
| Inter (font) | 4.x | SIL OFL 1.1 | embedded font | [third-party/INTER-FONT.md](third-party/INTER-FONT.md) |
| Godot grammars (godot-vscode-plugin) | 2.7.1 | MIT | grammar files (Grammars/godot) | [third-party/GODOT-GRAMMARS.md](third-party/GODOT-GRAMMARS.md) |
| Bootstrap class list | 5.3.9 | MIT | data file (class names only) | [third-party/BOOTSTRAP.md](third-party/BOOTSTRAP.md) |

The system web view used by the live preview (WebView2 on Windows) is not shipped – see [third-party/WEBVIEW-RUNTIMES.md](third-party/WEBVIEW-RUNTIMES.md).

Language servers (vscode-langservers-extracted, typescript-language-server, csharp-ls, pyright, the Godot editor) are **not shipped**: CodeNova starts them when they are installed on the computer. They keep their own licenses. The integrated terminal starts the shells of the system (PowerShell, cmd, Git Bash) through Windows ConPTY.

Shared license texts: [MIT](third-party/LICENSE-MIT.md) · [SIL Open Font License 1.1](third-party/LICENSE-OFL-1.1.md)

Build-time only (not shipped): xUnit (Apache-2.0), Microsoft.NET.Test.Sdk (MIT), Inno Setup (own license, installer only).
