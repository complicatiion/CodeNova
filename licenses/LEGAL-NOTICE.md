# Legal Notice

## Disclaimer

CodeNova is provided **"as is"**, without warranty of any kind, express or implied, including but not limited to the warranties of merchantability, fitness for a particular purpose and non-infringement (see the MIT License in [LICENSE.md](LICENSE.md)).

To the extent permitted by applicable law, the author is not liable for any damages arising from the use of CodeNova, including lost or damaged files, wrong encodings or line endings after a conversion, or files changed by "Replace in files". Mandatory statutory liability (e.g. for intent or gross negligence, fraudulently concealed defects, or under product liability law) remains unaffected.

## Working with files

- CodeNova writes files atomically (temporary file next to the target, then swapped in). Still: keep backups or version control for important data.
- **Replace in files** writes every file that is not open in an editor right away – there is no undo for those files.
- Converting an encoding can lose characters the target encoding cannot represent; CodeNova warns before saving such a file.

## Trademarks

Windows, Visual Studio Code, Notepad++ and all other names are trademarks of their respective owners. CodeNova uses generic symbols and is not affiliated with or endorsed by them.
