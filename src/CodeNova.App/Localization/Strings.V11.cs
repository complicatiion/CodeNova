namespace CodeNova.App.Localization;

/// <summary>Texts added in 0.1.1 (transparency, activity bar, context menu switch).</summary>
public static partial class Strings
{
    private static readonly Dictionary<string, string> En11 = new()
    {
        ["Settings.Transparency"] = "Transparency effects",
        ["Settings.TransparencyHint"] = "Windows 11 Mica behind side bar and panels.",
        ["Activity.Title"] = "Activity bar",
        ["Activity.Hint"] = "Hidden panels stay in the menu and on their shortcuts.",
        ["Activity.ExtensionsHint"] = "Not complete yet.",
        ["Settings.ShellEnable"] = "Context menu entries",
        ["Settings.ShellHint"] = "\"Edit with CodeNova\" for files, \"Open folder\" for folders.\nWindows 11: under \"Show more options\".",
        ["Shell.OpenWith"] = "Edit with CodeNova",
        ["Shell.OpenFolderWith"] = "Open folder with CodeNova",
        ["Settings.ThemeMica"] = "Dark gray",
        ["Settings.SystemAccent"] = "Windows accent color",
        ["Settings.SystemAccentHint"] = "Uses the accent from the Windows settings."
    };

    private static readonly Dictionary<string, string> De11 = new()
    {
        ["Settings.Transparency"] = "Transparenzeffekte",
        ["Settings.TransparencyHint"] = "Windows-11-Mica hinter Seitenleiste und Panels.",
        ["Activity.Title"] = "Aktivitätsleiste",
        ["Activity.Hint"] = "Ausgeblendete Panels bleiben im Menü und per Tastenkürzel.",
        ["Activity.ExtensionsHint"] = "Noch nicht fertig.",
        ["Settings.ShellEnable"] = "Kontextmenü-Einträge",
        ["Settings.ShellHint"] = "„Mit CodeNova bearbeiten“ für Dateien, „Ordner öffnen“ für Ordner.\nWindows 11: unter „Weitere Optionen anzeigen“.",
        ["Shell.OpenWith"] = "Mit CodeNova bearbeiten",
        ["Shell.OpenFolderWith"] = "Ordner mit CodeNova öffnen",
        ["Settings.ThemeMica"] = "Dunkelgrau",
        ["Settings.SystemAccent"] = "Windows-Akzentfarbe",
        ["Settings.SystemAccentHint"] = "Nutzt die Akzentfarbe aus den Windows-Einstellungen."
    };

    private static void Merge11(Dictionary<string, string> en, Dictionary<string, string> de)
    {
        foreach (var (k, v) in En11) en[k] = v;
        foreach (var (k, v) in De11) de[k] = v;
    }
}
