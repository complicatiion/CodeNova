using System.Text.Json;

namespace CodeNova.Core.Updates;

public sealed record ReleaseAsset(string Name, string Url, long Size);

/// <summary>Latest GitHub release: tag (plain "0.0.8", a leading "v" is tolerated), notes, page and assets.</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string Name, string Notes, string PageUrl, DateTime? Published, IReadOnlyList<ReleaseAsset> Assets)
{
    /// <summary>The file to download: the setup (*setup*.exe), else any .exe, else a .zip.</summary>
    public ReleaseAsset? PreferredAsset =>
        Assets.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase))
        ?? Assets.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        ?? Assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

    /// <summary>"0.0.8", "v0.0.8", "0.0.8-beta" → 0.0.8; null when it is no version.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim().TrimStart('v', 'V');
        var end = 0;
        while (end < t.Length && (char.IsAsciiDigit(t[end]) || t[end] == '.')) end++;
        t = t[..end].Trim('.');
        if (t.Length == 0) return null;
        var parts = t.Split('.');
        if (parts.Length == 1) t += ".0";
        return Version.TryParse(t, out var v) ? Normalize(v) : null;
    }

    /// <summary>Missing parts count as 0 so 0.0.8 == 0.0.8.0.</summary>
    public static Version Normalize(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build), Math.Max(0, v.Revision));

    /// <summary>Reads the JSON of GET /repos/{owner}/{repo}/releases/latest.</summary>
    public static ReleaseInfo? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
            var tag = r.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var version = ParseVersion(tag);
            if (version is null) return null;
            var assets = new List<ReleaseAsset>();
            if (r.TryGetProperty("assets", out var a) && a.ValueKind == JsonValueKind.Array)
            {
                foreach (var x in a.EnumerateArray())
                {
                    var name = x.TryGetProperty("name", out var n) ? n.GetString() : null;
                    var url = x.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    var size = x.TryGetProperty("size", out var s) && s.TryGetInt64(out var sz) ? sz : 0;
                    if (name is not null && url is not null) assets.Add(new ReleaseAsset(name, url, size));
                }
            }

            DateTime? published = r.TryGetProperty("published_at", out var p) && p.TryGetDateTime(out var pd) ? pd : null;
            return new ReleaseInfo(version, tag,
                r.TryGetProperty("name", out var nm) && nm.GetString() is { Length: > 0 } name2 ? name2 : tag,
                r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                r.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "",
                published, assets);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public bool IsNewerThan(string currentVersion) => ParseVersion(currentVersion) is { } current && Version > current;
}
