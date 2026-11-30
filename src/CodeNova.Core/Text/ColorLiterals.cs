using System.Globalization;
using System.Text.RegularExpressions;

namespace CodeNova.Core.Text;

public readonly record struct Rgba(byte R, byte G, byte B, byte A = 255);

public enum ColorFormat
{
    Hex3,
    Hex4,
    Hex6,
    Hex8,
    Rgb,
    Rgba,
    Hsl,
    Hsla
}

/// <summary>A color literal found in source text.</summary>
public sealed record ColorMatch(int Index, int Length, Rgba Color, ColorFormat Format, bool Upper, bool Argb);

/// <summary>Options per document: short hex only in style languages, ARGB order for XAML.</summary>
public readonly record struct ColorScanOptions(bool AllowShortHex, bool ArgbHex);

/// <summary>Finds and formats color literals: #RGB, #RGBA, #RRGGBB, #RRGGBBAA (or #AARRGGBB for XAML), rgb()/rgba(), hsl()/hsla().</summary>
public static partial class ColorLiterals
{
    [GeneratedRegex(@"(?<![\w&#])#(?<hex>[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{4}|[0-9a-fA-F]{3})(?![\w-])|\b(?<fn>rgba?|hsla?)\(\s*(?<args>[^()]{1,64}?)\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex LiteralRegex();

    [GeneratedRegex(@"[\s,/]+", RegexOptions.CultureInvariant)]
    private static partial Regex ArgSeparator();

    /// <summary>File extensions where colors are common enough to show #RGB and #RGBA as well.</summary>
    public static readonly HashSet<string> StyleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".css", ".scss", ".sass", ".less", ".styl", ".html", ".htm", ".vue", ".svelte", ".svg", ".xaml", ".axaml", ".js", ".jsx", ".ts", ".tsx"
    };

    public static ColorScanOptions OptionsFor(string? extension) => new(
        AllowShortHex: extension is not null && StyleExtensions.Contains(extension),
        ArgbHex: extension is ".xaml" or ".axaml");

    /// <summary>First literal at or after <paramref name="start"/> (searching <paramref name="text"/> up to <paramref name="end"/>).</summary>
    public static ColorMatch? FindFirst(string text, int start, int end, ColorScanOptions options)
    {
        var regex = LiteralRegex();
        // startat (not a substring) so the look-behind still sees the character before the literal.
        var m = regex.Match(text, start);
        while (m.Success && m.Index + m.Length <= end)
        {
            if (TryParse(m, options) is { } match) return match;
            m = m.NextMatch();
        }

        return null;
    }

    public static IEnumerable<ColorMatch> FindAll(string text, ColorScanOptions options)
    {
        foreach (Match m in LiteralRegex().Matches(text))
        {
            if (TryParse(m, options) is { } match) yield return match;
        }
    }

    private static ColorMatch? TryParse(Match m, ColorScanOptions options)
    {
        if (m.Groups["hex"].Success)
        {
            var hex = m.Groups["hex"].Value;
            if (hex.Length <= 4 && !options.AllowShortHex) return null;
            var upper = hex.Any(char.IsUpper) && !hex.Any(char.IsLower);
            var color = ParseHex(hex, options.ArgbHex, out var format);
            return new ColorMatch(m.Index, m.Length, color, format, upper, options.ArgbHex);
        }

        var fn = m.Groups["fn"].Value.ToLowerInvariant();
        var args = ArgSeparator().Split(m.Groups["args"].Value.Trim()).Where(a => a.Length > 0).ToArray();
        if (args.Length is < 3 or > 4) return null;
        try
        {
            var alpha = args.Length == 4 ? ParseAlpha(args[3]) : (byte)255;
            if (fn.StartsWith("rgb", StringComparison.Ordinal))
            {
                var rgba = new Rgba(ParseChannel(args[0]), ParseChannel(args[1]), ParseChannel(args[2]), alpha);
                return new ColorMatch(m.Index, m.Length, rgba, fn == "rgba" || args.Length == 4 ? ColorFormat.Rgba : ColorFormat.Rgb, false, false);
            }

            var h = ParseNumber(args[0].Replace("deg", "", StringComparison.OrdinalIgnoreCase));
            var s = ParsePercent(args[1]);
            var l = ParsePercent(args[2]);
            var (r, g, b) = HslToRgb(h, s, l);
            return new ColorMatch(m.Index, m.Length, new Rgba(r, g, b, alpha), fn == "hsla" || args.Length == 4 ? ColorFormat.Hsla : ColorFormat.Hsl, false, false);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static Rgba ParseHex(string hex, bool argb, out ColorFormat format)
    {
        static byte Nib(char c) => (byte)(Convert.ToByte(c.ToString(), 16) * 17);
        static byte Byte(string s, int i) => byte.Parse(s.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        switch (hex.Length)
        {
            case 3:
                format = ColorFormat.Hex3;
                return new Rgba(Nib(hex[0]), Nib(hex[1]), Nib(hex[2]));
            case 4:
                format = ColorFormat.Hex4;
                return argb ? new Rgba(Nib(hex[1]), Nib(hex[2]), Nib(hex[3]), Nib(hex[0])) : new Rgba(Nib(hex[0]), Nib(hex[1]), Nib(hex[2]), Nib(hex[3]));
            case 6:
                format = ColorFormat.Hex6;
                return new Rgba(Byte(hex, 0), Byte(hex, 2), Byte(hex, 4));
            default:
                format = ColorFormat.Hex8;
                return argb ? new Rgba(Byte(hex, 2), Byte(hex, 4), Byte(hex, 6), Byte(hex, 0)) : new Rgba(Byte(hex, 0), Byte(hex, 2), Byte(hex, 4), Byte(hex, 6));
        }
    }

    private static double ParseNumber(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : throw new FormatException(s);

    private static byte ParseChannel(string s) => s.EndsWith('%')
        ? ClampByte(ParseNumber(s[..^1]) * 255 / 100)
        : ClampByte(ParseNumber(s));

    private static byte ParseAlpha(string s) => s.EndsWith('%')
        ? ClampByte(ParseNumber(s[..^1]) * 255 / 100)
        : ClampByte(ParseNumber(s) * 255);

    private static double ParsePercent(string s) => Math.Clamp(ParseNumber(s.TrimEnd('%')) / 100d, 0, 1);

    private static byte ClampByte(double v) => (byte)Math.Clamp(Math.Round(v, MidpointRounding.AwayFromZero), 0, 255);

    public static (byte R, byte G, byte B) HslToRgb(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360 / 360d;
        if (s <= 0)
        {
            var gray = ClampByte(l * 255);
            return (gray, gray, gray);
        }

        var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;
        static double Hue(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1d / 6) return p + (q - p) * 6 * t;
            if (t < 1d / 2) return q;
            if (t < 2d / 3) return p + (q - p) * (2d / 3 - t) * 6;
            return p;
        }

        return (ClampByte(Hue(p, q, h + 1d / 3) * 255), ClampByte(Hue(p, q, h) * 255), ClampByte(Hue(p, q, h - 1d / 3) * 255));
    }

    public static (double H, double S, double L) RgbToHsl(Rgba c)
    {
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (Math.Abs(max - min) < 1e-9) return (0, 0, l);
        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h;
        if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        return (h * 60, s, l);
    }

    /// <summary>Formats a color in the style of the original literal; a hex literal gains an alpha part when needed.</summary>
    public static string Format(Rgba c, ColorFormat format, bool upper, bool argb)
    {
        string Hex(byte v) => v.ToString(upper ? "X2" : "x2", CultureInfo.InvariantCulture);
        string Alpha() => (c.A / 255d).ToString("0.##", CultureInfo.InvariantCulture);
        switch (format)
        {
            case ColorFormat.Hex3 or ColorFormat.Hex6 when c.A == 255:
                return "#" + Hex(c.R) + Hex(c.G) + Hex(c.B);
            case ColorFormat.Hex3 or ColorFormat.Hex4 or ColorFormat.Hex6 or ColorFormat.Hex8:
                return argb ? "#" + Hex(c.A) + Hex(c.R) + Hex(c.G) + Hex(c.B) : "#" + Hex(c.R) + Hex(c.G) + Hex(c.B) + Hex(c.A);
            case ColorFormat.Rgb when c.A == 255:
                return $"rgb({c.R}, {c.G}, {c.B})";
            case ColorFormat.Rgb or ColorFormat.Rgba:
                return $"rgba({c.R}, {c.G}, {c.B}, {Alpha()})";
            default:
                var (h, s, l) = RgbToHsl(c);
                var hsl = string.Create(CultureInfo.InvariantCulture, $"{Math.Round(h)}, {Math.Round(s * 100)}%, {Math.Round(l * 100)}%");
                return format == ColorFormat.Hsl && c.A == 255 ? $"hsl({hsl})" : $"hsla({hsl}, {Alpha()})";
        }
    }
}
