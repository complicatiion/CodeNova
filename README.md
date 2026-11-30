# CodeNova

**A fast, open-source editor for code and text – the clean look of a modern editor with the everyday depth of a classic one.**

![CodeNova](/preview/favicon.png)

![CodeNova](/preview/preview-collage.png)

CodeNova opens your files in **tabs**, shows a whole project folder in the **explorer**, highlights **hundreds of languages** and stays smooth with **very large files**. Encodings and line endings are always visible in the status bar and can be changed with two clicks – like you know it from Notepad++. Tabs can be put **side by side** or pulled out into **their own window**.

## What's inside

| Area | Features |
| --- | --- |
| **Editor** | Syntax highlighting for hundreds of languages (TextMate grammars), line numbers, current line, matching brackets, word wrap, visible spaces / tabs / line endings, zoom (Ctrl + mouse wheel), rectangular selection (Alt + drag), duplicate / delete / move lines, toggle line comment, UPPER / lower case, trim trailing whitespace |
| **Colors in code** | `#FF5733`, `rgb()`, `rgba()`, `hsl()` get a small color block in front – click it to change the color with a color picker, the code updates live (XAML `#AARRGGBB` is understood) |
| **Tabs & windows** | Tabs with unsaved-marker, middle click closes, drag to reorder, **split view** (right or down) – the same file can be open on both sides; drag a tab onto the other side, onto another CodeNova window or out of the window to open a **new window** |
| **Explorer** | Folder tree on the left, loads only what you open (big projects and `node_modules` stay fast), new file / folder, rename, delete (recycle bin), copy path, show in Explorer, updates itself when files change |
| **Live preview** | HTML pages in a preview tab next to the code (or in your browser) – **live edit**: changes appear while you type, CSS without reloading; device widths for phone and tablet; built-in local web server, so `fetch()` and modules work |
| **Code intelligence** | Suggestions while typing (`Ctrl+Space`): language servers, **snippets** with tab stops (VS Code format, your own too), words of the file; **hover** info, **signature help**, **go to definition** (`F12` / `Ctrl+click`), errors and warnings as squiggles and in the **Problems** panel; auto-closing brackets and quotes |
| **Terminal & tasks** | Integrated **terminal** (PowerShell, cmd, Git Bash – several at once), **tasks** from `package.json`, `project.godot`, `.sln`/`.csproj` or `.codenova/tasks.json` – build with `Ctrl+Shift+B`, run with `F5`; output with **clickable file positions** |
| **Web** | **Emmet** (`ul>li*3` + Tab), class suggestions in `class="…"` from your stylesheets and **Bootstrap 5**, Bootstrap snippets, **New Bootstrap project**, image preview when hovering a path, preview through your own web server (e.g. WEBit) |
| **Game engines** | **Godot:** GDScript, scenes, resources and shaders highlighted, completion and errors from the Godot editor, CodeNova as Godot's external editor, run the project; **Unity:** shaders, USS/UXML, `.meta` files hidden and moved along, Unity snippets, follow `Editor.log` with clickable compiler errors |
| **Search** | Find & replace in the file (regex, match case, whole word), **find in files** of the open folder with include / exclude filters and results by file and line, **replace in files** |
| **Encoding** | Detects UTF-8, UTF-8 with BOM, UTF-16 LE/BE, ANSI; reopen with another encoding or save with another one (UTF-8, UTF-16, ANSI, Windows-1252, ISO-8859-1/-15, Windows-1250/-1251, OEM 850/437, ASCII); warns before characters would be lost |
| **Line endings** | Shows CRLF / LF / CR (and a warning for mixed endings), converts with one click |
| **Large files** | From 50 MB (adjustable) the large file mode switches off highlighting, color blocks and word wrap – scrolling stays smooth; files up to 768 MB can be opened |
| **Safety** | Atomic saving (no half-written files), warning when a file was changed by another program, reload from disk |
| **Personalization** | Dark, dark gray, light or follow system, optional Windows 11 transparency (Mica), any accent color via color picker, smooth animations (can be switched off), editor font and size, tab size, spaces or tabs, English / German |
| **Windows integration** | "Open with CodeNova" in the Explorer context menu for files and folders, **file type registration** per group (Open with, Default apps), `codenova .` in the terminal, one running CodeNova for everything |

## Requirements

- **Windows** 10 (1607) / 11 or Windows Server 2016 – 2025, 64-bit.
- Everything is included – **no .NET or other runtime to install**.

## Quick start

1. Download `codenova_vX.Y.Z_setup.exe` or the portable ZIP from the [releases](https://github.com/complicatiion/CodeNova/releases) and start **CodeNova**.
2. The setup installs for all users by default (*only for me* works without admin rights). You can choose: desktop icon, **"Edit with CodeNova" in the context menu**, CodeNova in **"Open with"**, **CodeNova in the PATH**, hint texts, Windows 11 transparency, Windows accent color and the update check. These are only start values – everything can be changed later in the settings.
3. **File → Open folder** (Ctrl+Shift+O) shows a project in the explorer – or right-click a folder in Windows Explorer → *Open folder with CodeNova*. In a terminal: `codenova .`
4. Click a file in the explorer to open it. Drag files onto the window to open them as well.
5. **Ctrl+Shift+F** searches the whole folder. **Ctrl+F** / **Ctrl+H** search and replace in the current file.
6. The status bar at the bottom shows line and column, indentation, **encoding**, **line endings** and the **language** – click any of them to change it.

## Encoding and line endings

- **Reopen with encoding** reads the file again with the encoding you pick – use it when umlauts look wrong (the file is not changed).
- **Save with encoding** converts the file the next time you save it. If the new encoding cannot store every character, CodeNova tells you which one and offers UTF-8 instead.
- **Line endings:** *Encoding → Convert to Windows (CRLF) / Unix (LF) / classic Mac (CR)* or click CRLF / LF in the status bar. A warning sign next to it means the file has mixed line endings.
- New files use UTF-8 and CRLF – change it under **Settings → Files**.

## Live preview

1. Open an HTML file (or a folder with an `index.html`) and press **Ctrl+Shift+V** – or click the globe in the tab bar.
2. The page opens next to the code. Type – after a short pause the preview shows your changes, **without saving**. CSS is swapped in place; HTML and JavaScript reload the page and keep the scroll position.
3. The phone / tablet / monitor buttons set the page width; **Live** switches between "update while typing" and "update on save".
4. *View → Live preview in browser* shows the same live page in your default browser – it updates there as well.

The preview runs a small web server for the folder on `127.0.0.1` (only reachable from your computer). Needs the Microsoft Edge WebView2 Runtime – part of Windows 11 and current Windows 10; the setup installs it if missing.

## Settings in a hurry

**Quick settings** at the top of the settings page hold the switches most people change first – theme, language, hints, animations, word wrap, breadcrumbs, overview ruler, suggestions and hot exit. Hint lines (round **i**) are off by default – switch them on with *Show hints*.

*Appearance → Windows accent color* takes the accent from the Windows settings (off by default). *Transparency effects* puts Windows 11 Mica behind the side bar and panels (off by default). *Activity bar* hides buttons you never use – the panels stay in the menu and on their shortcuts.

CodeNova stays fast with big files: breadcrumbs, outline, Git marks, folding, the overview ruler and suggestions switch off by themselves in large file mode, and each of them can be turned off for good.

## Git

With Git for Windows installed, CodeNova shows changed files in color (M, A, U, D) in the explorer and marks changed lines next to the line numbers. The **Source control** panel (activity bar) lists staged files and changes – stage, unstage, discard, see the diff, write a message and **Commit**, **Pull** and **Push**.

## Outline and breadcrumbs

The bar above the editor shows *folder › file › function*; click a folder to find it in the explorer or a symbol to jump to another one. The **Outline** (activity bar) lists all functions and classes of the file.

## Updates

*About → Updates and download*: switch on **Check for updates** (off by default; CodeNova asks once before it contacts GitHub and then looks at the latest release of the repository). A newer version shows up in the status bar; **Download** saves the setup in your Downloads folder, **Install** starts it. Nothing is downloaded without your click.

## Finding your way

- **Middle mouse button:** press the wheel and move the mouse to scroll like in a web browser – in the editor, the settings and every list.

- **Ctrl+Shift+P** (or **F1**) opens the **command palette** – every command of the menus, just type a few letters.
- **Ctrl+P** jumps to a file of the folder (`mwvm` finds `MainWindowViewModel.cs`, `app.ts:42` opens line 42).
- **Ctrl+R** lists the functions and classes of the file; **Shift+F12** finds references, **F2** renames a symbol in all files, **Shift+Alt+F** formats the document (with a language server).
- Code can be **folded** with the small arrows next to the line numbers; *View → Fold all / Unfold all*.
- **Hot exit:** close CodeNova without saving – unsaved and new files are back on the next start (*Settings → Files*).

## Code intelligence

- Suggestions appear while you type; **Ctrl+Space** shows them at any time. **Tab** or **Enter** inserts – snippets then jump from field to field with **Tab** (`Shift+Tab` back, `Esc` ends).
- Type a snippet prefix (e.g. `bs-card`, `u-mono`, `func`) and press **Tab**. Your own snippets: *Tools → Edit snippets of this language* (VS Code snippet format).
- **Language servers** give real completion, hover, errors and *go to definition*. They are not part of CodeNova – install the ones you need once and CodeNova finds them (*Settings → Language servers* shows the command and whether one was found):

| Languages | Install |
| --- | --- |
| HTML, CSS / SCSS / Less, JSON | `npm install -g vscode-langservers-extracted` |
| JavaScript, TypeScript | `npm install -g typescript typescript-language-server` |
| C# | `dotnet tool install --global csharp-ls` |
| Python | `npm install -g pyright` |
| GDScript | nothing – keep the Godot editor open with the project |

- **F12** or **Ctrl+click** goes to a definition. On a path in quotes (`src="img/logo.png"`, `href="about.html"`, `res://player.gd`) it opens that file; hovering an image path shows a small preview.
- **F8** jumps to the next problem, **Ctrl+Shift+M** shows the Problems panel.

## Terminal and tasks

- **Ctrl+Ö** (US keyboard: ``Ctrl+` ``) shows the terminal, *Terminal → New terminal with…* picks PowerShell, cmd or Git Bash. The terminal starts in the open folder.
- **Terminal → Run task…** lists the tasks of the folder: npm scripts, Godot (run, open editor, check scripts), `dotnet build / test / run` and your own in `.codenova/tasks.json` (*Terminal → Configure tasks* creates one). `Ctrl+Shift+B` runs the build task, `F5` the run task, `Shift+F5` stops.
- Task output appears in the **Output** panel; file positions like `Program.cs(12,5)`, `app.ts:3:1` or `res://player.gd:7` are links – errors also show up under **Problems**.

## Godot and Unity

- **Godot:** *Tools → Godot → Use CodeNova as external editor…* shows the settings for Godot (*Exec Flags* `--goto {file}:{line}:{col}`). Double clicking a script or an error in Godot then opens it in CodeNova at the right line. With the Godot editor open, GDScript gets completion, hover and errors. *Run project* starts the game (set the Godot path under *Settings → Game engines* if `godot` is not in the PATH).
- **Unity:** set CodeNova as *External Script Editor* in Unity (*Preferences → External Tools*, arguments `--goto "$(File):$(Line):$(Column)"`). `.meta` files are hidden in the explorer and follow when you rename or delete an asset. *Tools → Unity → Follow Editor.log* shows Unity's log with clickable compiler errors.

## Web projects

- *Tools → Web → New Bootstrap project…* creates `index.html`, `css/style.css` and `js/main.js` with Bootstrap 5 and opens the live preview.
- In `class="…"` CodeNova suggests the classes of your stylesheets (also compiled Tailwind output) and of Bootstrap 5.
- **Emmet:** type `div.card>h5.card-title+p` and press **Tab**. `!` + Tab writes an HTML5 page.
- **Alt+click** an element in the live preview to jump to it in the HTML file.
- Your site runs in a real web server (WEBit, XAMPP, Laragon …)? *Tools → Web → Preview host for this folder…* – the preview then shows that address and reloads when you save.

## Split view and windows

- **View → Split right / Split down**, or the split button at the right of the tab bar, shows the current file a second time next to or below it – edits appear on both sides.
- Drag a tab onto the other side to move it there, onto another CodeNova window to move it into that window, or anywhere outside the window to open it in a **new window** (or right-click the tab → *Move tab to new window*).
- `Ctrl+Alt+←` / `→` switches between the two sides.

## Keyboard

| Keys | Action |
| --- | --- |
| `Ctrl+N` / `Ctrl+O` / `Ctrl+Shift+O` | new file / open file / open folder |
| `Ctrl+S` / `Ctrl+Shift+S` / `Ctrl+Alt+S` | save / save as / save all |
| `Ctrl+W`, middle click | close tab |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | next / previous tab |
| `Ctrl+Shift+N` | new window |
| `Ctrl+F` / `Ctrl+H` / `F3` / `Shift+F3` | find / replace / find next / find previous |
| `Ctrl+Shift+F` | find in files |
| `Ctrl+G` | go to line (also `line:column`) |
| `Ctrl+D` / `Ctrl+Shift+K` / `Alt+↑` `Alt+↓` | duplicate / delete / move lines |
| `Ctrl+#` (US keyboard: `Ctrl+/`) | toggle line comment |
| `Ctrl+Shift+U` / `Ctrl+U` | UPPERCASE / lowercase |
| `Ctrl+B` / `Ctrl+Shift+E` / `Ctrl+J` | side bar / explorer / bottom panel |
| `Alt+Z` | word wrap |
| `Ctrl` `+` / `-` / `0`, Ctrl + mouse wheel | zoom |
| `Ctrl+Shift+V` | live preview |
| `Ctrl+Space` / `Ctrl+Shift+Space` | suggestions / parameter info |
| `F12`, `Ctrl+click` | go to definition (or open the path under the cursor) |
| `F8` / `Ctrl+Shift+M` | next problem / Problems panel |
| ``Ctrl+` `` (German keyboard `Ctrl+Ö`) / ``Ctrl+Shift+` `` | terminal / new terminal |
| `Ctrl+Shift+B` / `F5` / `Shift+F5` | build task / run task / stop |
| `Tab` | expand snippet prefix or Emmet abbreviation, next snippet field |
| `Ctrl+Shift+P`, `F1` / `Ctrl+P` / `Ctrl+R` | command palette / go to file / go to symbol |
| `Shift+F12` / `F2` / `Shift+Alt+F` | references / rename symbol / format document |
| `Ctrl+,` | settings |
| `F11` | full screen |
| Explorer: `Enter`, `F2`, `Del` | open, rename, delete |

## Context menu

*Settings → Windows Explorer context menu* switches the entries in the classic context menu on or off: **Edit with CodeNova** for files, **Open folder with CodeNova** for folders and the folder background. On Windows 11 they are under *Show more options*. The setup adds them by default.

## File types

*Settings → File types* registers CodeNova for groups of file types (text, web, data, scripts, .NET, C/C++/Java/Go/Rust, Godot, Unity). CodeNova then appears in **"Open with"** and in **Windows Settings → Default apps**. File types without any program open with CodeNova right away; for the others Windows lets only you choose – *Windows default apps* opens the right page. The setup offers the same as checkboxes. Everything can be removed again by unchecking and *Apply*.

## Portable mode

Put an empty file named `portable.mode` next to `CodeNova.exe` – the portable ZIP already contains it. All settings then stay in the `data` folder next to CodeNova, and CodeNova changes nothing on the computer (no context menu entries unless you add them in the settings).

## Uninstall

- **Setup:** *Windows Settings → Apps → CodeNova* – removes the context menu, "Open with" and PATH entries and asks whether your settings should be deleted.
- **Portable:** delete the folder.

## Privacy

Everything runs locally: no account, no telemetry, no network access. Settings live in `%AppData%\CodeNova\settings.json` (portable: `data` next to the program). Details: [licenses/PRIVACY.md](licenses/PRIVACY.md).

## Important notes

- **Replace in files** changes files that are not open right away – there is no undo for those. Use version control or a backup for important projects.
- Converting to an encoding such as ANSI or ASCII can lose characters; CodeNova warns before it saves such a file.
- On Windows 11 the context menu entries are under **"Show more options"** (classic context menu).
- The live preview needs the WebView2 Runtime; without it, use *Live preview in browser*.
- Git integration uses the installed git; language servers (autocomplete, errors) must be installed separately (*Settings → Extensions*).
- **Found a bug?** *Help → Copy diagnostic info* and the newest file from *Help → Open logs folder* make a report much easier to follow.

## Credits

The interface is made with **[Avalonia UI](https://avaloniaui.net/)** and **[CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)** on **[.NET](https://dotnet.microsoft.com/)**. Editor engine: **[AvaloniaEdit](https://github.com/AvaloniaUI/AvaloniaEdit)**, syntax highlighting: **[TextMateSharp](https://github.com/danipen/TextMateSharp)** with the grammars and themes of Visual Studio Code. Icons: **[Lucide](https://lucide.dev)**, font: **[Inter](https://rsms.me/inter/)**. Licenses: [licenses/README.md](licenses/README.md).

## Project & Copyright

CodeNova is a personal software project by **Sven Klocke** (*sksdesign | complicatiion*).

**Project repository:** [github.com/complicatiion/CodeNova](https://github.com/complicatiion/CodeNova)  
**Website:** [sksdesign.de](https://sksdesign.de)

CodeNova is released under the **MIT License** ([LICENSE.md](LICENSE.md)). It is provided without warranty; liability is limited to the extent permitted by law – see [licenses/LEGAL-NOTICE.md](licenses/LEGAL-NOTICE.md) and [licenses/COPYRIGHT.md](licenses/COPYRIGHT.md). Third-party components keep their own copyrights and licenses: [licenses/README.md](licenses/README.md).

Note: Windows, Visual Studio Code, Notepad++ and all other names are trademarks of their respective owners. CodeNova uses generic symbols and is not affiliated with or endorsed by them.
