# System web views (not shipped)

The embedded live preview (Avalonia.Controls.WebView, MIT – see [AVALONIA.md](AVALONIA.md)) hosts the web view of the operating system. None of these engines is part of the CodeNova packages.

| System | Engine | How it gets there | License |
| --- | --- | --- | --- |
| Windows | Microsoft Edge WebView2 Runtime (Evergreen) | Preinstalled on Windows 11 and current Windows 10. Otherwise the CodeNova setup downloads Microsoft's Evergreen bootstrapper and installs the runtime (or uses a bootstrapper placed next to the setup script at build time). | Microsoft software license terms of the WebView2 Runtime; the bootstrapper may be distributed with applications |
| macOS | WKWebView (WebKit) | Part of macOS | Apple / WebKit (LGPL/BSD) |
| Linux | WebKitGTK 4.1 (or 4.0) | system package (CodeNova packages target Windows) | LGPL-2.1 (WebKitGTK) |

The portable Windows ZIP does not install anything: without the WebView2 runtime the live preview opens in the default browser.
