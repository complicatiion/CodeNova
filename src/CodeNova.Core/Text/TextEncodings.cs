using System.Globalization;
using System.Text;

namespace CodeNova.Core.Text;

/// <summary>A text encoding the user can choose (status bar, Encoding menu). <see cref="CodePage"/> 0 = ANSI code page of the system.</summary>
public sealed record EncodingOption(string Id, string Name, int CodePage, bool Bom)
{
    public const int AnsiCodePage = 0;

    public bool IsUnicode => CodePage is 65001 or 1200 or 1201 or 12000;

    /// <summary>Short label for the status bar ("UTF-8", "UTF-8 BOM", "Windows-1252" …).</summary>
    public string Short => Id switch
    {
        "utf-8" => "UTF-8",
        "utf-8-bom" => "UTF-8 BOM",
        "utf-16le" => "UTF-16 LE",
        "utf-16be" => "UTF-16 BE",
        "utf-32le" => "UTF-32 LE",
        "ansi" => "ANSI (" + TextEncodings.AnsiName + ")",
        _ => Name
    };

    /// <summary>Encoding without preamble handling (the BOM is written/stripped by <see cref="TextFile"/>).</summary>
    public Encoding GetEncoding() => CodePage switch
    {
        65001 => new UTF8Encoding(false, false),
        1200 => new UnicodeEncoding(false, false, false),
        1201 => new UnicodeEncoding(true, false, false),
        12000 => new UTF32Encoding(false, false, false),
        AnsiCodePage => TextEncodings.Ansi,
        _ => TextEncodings.FromCodePage(CodePage)
    };

    public byte[] Preamble => !Bom ? [] : CodePage switch
    {
        65001 => [0xEF, 0xBB, 0xBF],
        1200 => [0xFF, 0xFE],
        1201 => [0xFE, 0xFF],
        12000 => [0xFF, 0xFE, 0x00, 0x00],
        _ => []
    };
}

/// <summary>Known encodings, detection and the ANSI code page of the system.</summary>
public static class TextEncodings
{
    static TextEncodings()
    {
        // Windows code pages (1250, 1252, 850 …) are not part of .NET by default.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static readonly EncodingOption Utf8 = new("utf-8", "UTF-8", 65001, false);
    public static readonly EncodingOption Utf8Bom = new("utf-8-bom", "UTF-8 with BOM", 65001, true);
    public static readonly EncodingOption Utf16Le = new("utf-16le", "UTF-16 LE (BOM)", 1200, true);
    public static readonly EncodingOption Utf16Be = new("utf-16be", "UTF-16 BE (BOM)", 1201, true);
    public static readonly EncodingOption Utf32Le = new("utf-32le", "UTF-32 LE (BOM)", 12000, true);
    public static readonly EncodingOption AnsiOption = new("ansi", "ANSI (system code page)", EncodingOption.AnsiCodePage, false);

    /// <summary>Order of the Encoding menu.</summary>
    public static IReadOnlyList<EncodingOption> All { get; } =
    [
        Utf8,
        Utf8Bom,
        Utf16Le,
        Utf16Be,
        AnsiOption,
        new("ascii", "US-ASCII", 20127, false),
        new("windows-1252", "Western European (Windows-1252)", 1252, false),
        new("iso-8859-1", "Western European (ISO-8859-1)", 28591, false),
        new("iso-8859-15", "Western European (ISO-8859-15)", 28605, false),
        new("windows-1250", "Central European (Windows-1250)", 1250, false),
        new("windows-1251", "Cyrillic (Windows-1251)", 1251, false),
        new("ibm850", "DOS Western European (OEM 850)", 850, false),
        new("ibm437", "DOS United States (OEM 437)", 437, false),
        Utf32Le
    ];

    public static EncodingOption ById(string? id) => All.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Utf8;

    /// <summary>ANSI code page of the system (Windows-1252 on western Windows; 1252 elsewhere).</summary>
    public static int AnsiCodePage
    {
        get
        {
            var cp = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
            return cp is 0 or 65001 ? 1252 : cp;
        }
    }

    public static Encoding Ansi => FromCodePage(AnsiCodePage);

    public static string AnsiName => "Windows-" + AnsiCodePage;

    public static Encoding FromCodePage(int codePage)
    {
        try
        {
            return Encoding.GetEncoding(codePage);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return Encoding.Latin1;
        }
    }

    /// <summary>
    /// Detects the encoding: BOM first, then UTF-16 without BOM (zero-byte pattern), then strict UTF-8 validation.
    /// Anything that is no valid UTF-8 is treated as ANSI – the same rule Notepad++ and VS Code use.
    /// </summary>
    public static EncodingOption Detect(ReadOnlySpan<byte> data, out int bomLength)
    {
        bomLength = 0;
        if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xFE && data[2] == 0 && data[3] == 0)
        {
            bomLength = 4;
            return Utf32Le;
        }

        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
        {
            bomLength = 3;
            return Utf8Bom;
        }

        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
        {
            bomLength = 2;
            return Utf16Le;
        }

        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
        {
            bomLength = 2;
            return Utf16Be;
        }

        if (LooksLikeUtf16(data, out var bigEndian))
        {
            return bigEndian ? Utf16Be with { Bom = false, Id = "utf-16be-nobom", Name = "UTF-16 BE" } : Utf16Le with { Bom = false, Id = "utf-16le-nobom", Name = "UTF-16 LE" };
        }

        return System.Text.Unicode.Utf8.IsValid(data) ? Utf8 : AnsiOption;
    }

    private static bool LooksLikeUtf16(ReadOnlySpan<byte> data, out bool bigEndian)
    {
        bigEndian = false;
        var sample = data[..Math.Min(data.Length, 64 * 1024)];
        if (sample.Length < 8) return false;
        int evenZero = 0, oddZero = 0;
        for (var i = 0; i + 1 < sample.Length; i += 2)
        {
            if (sample[i] == 0) evenZero++;
            if (sample[i + 1] == 0) oddZero++;
        }

        var pairs = sample.Length / 2;
        // Mostly-ASCII UTF-16 text has a zero in every high byte.
        if (oddZero > pairs * 0.4 && evenZero < pairs * 0.05) return true;
        if (evenZero > pairs * 0.4 && oddZero < pairs * 0.05)
        {
            bigEndian = true;
            return true;
        }

        return false;
    }

    /// <summary>Null bytes in the first 8 KB of a non-UTF-16/32 file: probably binary.</summary>
    public static bool LooksBinary(ReadOnlySpan<byte> data, EncodingOption encoding)
    {
        if (encoding.CodePage is 1200 or 1201 or 12000) return false;
        return data[..Math.Min(data.Length, 8192)].Contains((byte)0);
    }

    /// <summary>Index of the first character the encoding cannot represent, or -1.</summary>
    public static int FirstUnrepresentable(string text, EncodingOption option)
    {
        if (option.IsUnicode) return -1;
        var encoding = (Encoding)option.GetEncoding().Clone();
        encoding.EncoderFallback = EncoderFallback.ExceptionFallback;
        try
        {
            encoding.GetByteCount(text);
            return -1;
        }
        catch (EncoderFallbackException ex)
        {
            return Math.Max(0, ex.Index);
        }
    }
}
