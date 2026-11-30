using System.Text;
using CodeNova.Core.Files;
using CodeNova.Core.Search;
using CodeNova.Core.Text;

namespace CodeNova.Core.Tests;

public class EncodingTests
{
    [Fact]
    public void DetectsBoms()
    {
        Assert.Equal("utf-8-bom", TextEncodings.Detect([0xEF, 0xBB, 0xBF, 0x41], out var b1).Id);
        Assert.Equal(3, b1);
        Assert.Equal("utf-16le", TextEncodings.Detect([0xFF, 0xFE, 0x41, 0x00], out _).Id);
        Assert.Equal("utf-16be", TextEncodings.Detect([0xFE, 0xFF, 0x00, 0x41], out _).Id);
    }

    [Fact]
    public void ValidUtf8IsUtf8_InvalidIsAnsi()
    {
        Assert.Equal("utf-8", TextEncodings.Detect(Encoding.UTF8.GetBytes("Grüße"), out _).Id);
        Assert.Equal("ansi", TextEncodings.Detect([0x47, 0x72, 0xFC, 0xDF, 0x65], out _).Id);
    }

    [Fact]
    public void DetectsUtf16WithoutBom()
    {
        var bytes = Encoding.Unicode.GetBytes("Hello world, this is UTF-16");
        Assert.StartsWith("utf-16le", TextEncodings.Detect(bytes, out _).Id);
    }

    [Fact]
    public void RoundTripKeepsBom()
    {
        var path = Path.Combine(Path.GetTempPath(), "cn-" + Guid.NewGuid() + ".txt");
        try
        {
            TextFile.Save(path, "a\r\nb", TextEncodings.Utf8Bom);
            var loaded = TextFile.Load(path);
            Assert.Equal("utf-8-bom", loaded.Encoding.Id);
            Assert.Equal("a\r\nb", loaded.Text);
            Assert.Equal(LineEnding.CrLf, loaded.LineEnding);
            TextFile.Save(path, "x", TextEncodings.Utf8);
            Assert.Equal(new byte[] { 0x78 }, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void FindsUnrepresentableCharacters()
    {
        Assert.Equal(-1, TextEncodings.FirstUnrepresentable("abc", TextEncodings.ById("ascii")));
        Assert.Equal(2, TextEncodings.FirstUnrepresentable("ab€", TextEncodings.ById("ascii")));
    }
}

public class LineEndingTests
{
    [Fact]
    public void DetectsDominantAndMixed()
    {
        Assert.Equal(LineEnding.Lf, LineEndings.Detect("a\nb\nc\r\n", LineEnding.CrLf, out var mixed));
        Assert.True(mixed);
        Assert.Equal(LineEnding.CrLf, LineEndings.Detect("a", LineEnding.CrLf, out mixed));
        Assert.False(mixed);
    }

    [Fact]
    public void Normalizes()
    {
        Assert.Equal("a\r\nb\r\nc\r\n", LineEndings.Normalize("a\nb\rc\r\n", LineEnding.CrLf));
        Assert.Equal("a\nb\n", LineEndings.Normalize("a\r\nb\r\n", LineEnding.Lf));
    }
}

public class ColorLiteralTests
{
    private static readonly ColorScanOptions Css = new(true, false);

    [Theory]
    [InlineData("color: #FF5733;", 255, 87, 51, 255)]
    [InlineData("color: #f00;", 255, 0, 0, 255)]
    [InlineData("rgb(10, 20, 30)", 10, 20, 30, 255)]
    [InlineData("rgba(10 20 30 / 50%)", 10, 20, 30, 128)]
    [InlineData("hsl(0, 100%, 50%)", 255, 0, 0, 255)]
    public void Parses(string text, int r, int g, int b, int a)
    {
        var m = ColorLiterals.FindFirst(text, 0, text.Length, Css);
        Assert.NotNull(m);
        Assert.Equal(new Rgba((byte)r, (byte)g, (byte)b, (byte)a), m!.Color);
    }

    [Theory]
    [InlineData("&#123;")]
    [InlineData("#region")]
    [InlineData("issue #123")]
    public void IgnoresNonColors(string text)
    {
        Assert.Null(ColorLiterals.FindFirst(text, 0, text.Length, new ColorScanOptions(false, false)));
    }

    [Fact]
    public void XamlUsesArgb()
    {
        var m = ColorLiterals.FindFirst("#80FF0000", 0, 9, new ColorScanOptions(true, true))!;
        Assert.Equal(new Rgba(255, 0, 0, 128), m.Color);
        Assert.Equal("#80FF0000", ColorLiterals.Format(m.Color, m.Format, m.Upper, m.Argb));
    }

    [Fact]
    public void FormatKeepsStyle()
    {
        Assert.Equal("#ff5733", ColorLiterals.Format(new Rgba(255, 87, 51), ColorFormat.Hex6, false, false));
        Assert.Equal("rgba(1, 2, 3, 0.5)", ColorLiterals.Format(new Rgba(1, 2, 3, 128), ColorFormat.Rgb, false, false));
    }
}

public class SearchTests
{
    [Fact]
    public void FindsWholeWordsCaseInsensitive()
    {
        var regex = TextSearch.BuildRegex(new SearchOptions("foo", false, true, false), out _)!;
        var hits = TextSearch.FindInText("Foo food\nbar FOO", regex);
        Assert.Equal(2, hits.Count);
        Assert.Equal(2, hits[1].Line);
        Assert.Equal(5, hits[1].Column);
    }

    [Fact]
    public void InvalidRegexReportsError()
    {
        Assert.Null(TextSearch.BuildRegex(new SearchOptions("(", false, false, true), out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void LiteralReplaceIgnoresDollar()
    {
        var regex = TextSearch.BuildRegex(new SearchOptions("a", true, false, false), out _)!;
        Assert.Equal("$1b$1", TextSearch.Replace("aba", regex, "$1", false, out var n));
        Assert.Equal(2, n);
    }

    [Fact]
    public void ReplaceAtKeepsExcludedHits()
    {
        var regex = TextSearch.BuildRegex(new SearchOptions("a", true, false, false), out _)!;
        Assert.Equal("xbax", TextSearch.ReplaceAt("abaa", regex, "x", false, new HashSet<int> { 0, 3 }, out var n));
        Assert.Equal(2, n);
        var re2 = TextSearch.BuildRegex(new SearchOptions(@"(\w+)@", true, false, true), out _)!;
        Assert.Equal("<bob>", TextSearch.PreviewReplacement("bob@", re2, "<$1>", true));
    }

    [Theory]
    [InlineData("*.cs", "src/App.cs", true)]
    [InlineData("*.cs", "src/App.ts", false)]
    [InlineData("src/**/*.ts", "src/a/b/c.ts", true)]
    [InlineData("src/**/*.ts", "src/c.ts", true)]
    [InlineData("src/**/*.ts", "lib/c.ts", false)]
    public void GlobIncludes(string include, string path, bool expected)
    {
        Assert.Equal(expected, new PathFilter(include, null).Matches(path));
    }
}
