using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using CodeNova.Core.Lsp;
using CodeNova.Core.Tasks;
using CodeNova.Core.Text;
using CodeNova.Core.Web;

namespace CodeNova.Core.Tests;

public class SnippetTests
{
    [Fact]
    public void ExpandsTabStopsAndDefaults()
    {
        var r = Snippets.Expand("for (${1:i} = 0; $1 < ${2:n}; $1++) {\n\t$0\n}", null, "    ", "  ", "\n");
        Assert.Equal("for (i = 0; i < n; i++) {\n      \n    }", r.Text);
        Assert.Equal(2, r.Mirrors.Count);
        Assert.Equal(1, r.Stops[0].Index);
        Assert.Equal(5, r.Stops[0].Offset);
        Assert.Equal(1, r.Stops[0].Length);
        Assert.Equal(0, r.Stops[^1].Index);
        Assert.Equal(r.Text.IndexOf("      \n", StringComparison.Ordinal) + 6, r.Stops[^1].Offset);
    }

    [Fact]
    public void ChoicesVariablesAndEscapes()
    {
        var r = Snippets.Expand("${1|let,const|} \\$x = $TM_FILENAME_BASE;${2:${TM_FILENAME}}", Snippets.Variables(Path.Combine(Path.GetTempPath(), "app.js")));
        Assert.Equal("let $x = app;app.js", r.Text);
    }

    [Fact]
    public void ParsesSnippetFiles()
    {
        var list = Snippets.ParseFile("{ // c\n \"A\": { \"prefix\": [\"a\", \"b\"], \"body\": [\"x\", \"y\"], }, \"Bad\": 1 }");
        Assert.Equal(2, list.Count);
        Assert.Equal("x\ny", list[0].Body);
    }
}

public class EmmetTests
{
    [Theory]
    [InlineData("ul>li*2", "<ul>\n  <li></li>\n  <li></li>\n</ul>")]
    [InlineData("div.card#main", "<div id=\"main\" class=\"card\"></div>")]
    [InlineData("ul>li.item$*2>a{Link $}", "<ul>\n  <li class=\"item1\"><a href=\"\">Link 1</a></li>\n  <li class=\"item2\"><a href=\"\">Link 2</a></li>\n</ul>")]
    [InlineData("div>p^span", "<div>\n  <p></p>\n</div>\n<span></span>")]
    [InlineData("img", "<img src=\"\" alt=\"\">")]
    public void Expands(string abbr, string expected)
    {
        var r = Emmet.Expand(abbr)!;
        Assert.Equal(expected, r.Text);
    }

    [Fact]
    public void FindsAbbreviationBeforeCaret()
    {
        Assert.Equal("ul>li{a b}", Emmet.AbbreviationBefore("  x ul>li{a b}", 14));
        Assert.True(Emmet.LooksLikeAbbreviation("div"));
        Assert.False(Emmet.LooksLikeAbbreviation("hello"));
    }
}

public class TaskAndLocationTests
{
    [Fact]
    public void DetectsTasks()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cn-t-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, ".codenova"));
        File.WriteAllText(Path.Combine(dir, "package.json"), "{ \"scripts\": { \"build\": \"vite build\", \"dev\": \"vite\" } }");
        File.WriteAllText(Path.Combine(dir, "project.godot"), "");
        File.WriteAllText(Path.Combine(dir, ".codenova", "tasks.json"), "{ // c\n \"tasks\": [ { \"label\": \"Hi\", \"command\": \"echo\", \"args\": [\"x\"], \"group\": \"build\", \"default\": true } ] }");
        var tasks = TaskCatalog.Load(dir);
        Assert.Equal("Hi", TaskCatalog.DefaultFor(tasks, "build")!.Label);
        Assert.Equal("Godot: run project", TaskCatalog.DefaultFor(tasks, "run")!.Label);
        Assert.Contains(tasks, t => t.Label == "npm: dev");
        Directory.Delete(dir, true);
    }

    [Fact]
    public void ParsesGotoArguments()
    {
        Assert.Equal((@"C:\p\a.gd", 12, 5), Locations.ParseGoto(@"C:\p\a.gd:12:5"));
        Assert.Equal(("/p/a.gd", 3, 1), Locations.ParseGoto("/p/a.gd:3"));
        Assert.Equal((@"C:\p\a.gd", 1, 1), Locations.ParseGoto(@"C:\p\a.gd"));
    }

    [Fact]
    public void FindsLocations()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cn-l-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Assets"));
        File.WriteAllText(Path.Combine(dir, "Assets", "Foo.cs"), "");
        File.WriteAllText(Path.Combine(dir, "player.gd"), "");
        var a = Locations.Find("Assets/Foo.cs(42,13): error CS0103: x", [dir]);
        Assert.Single(a);
        Assert.Equal((42, 13, ProblemSeverity.Error), (a[0].Line, a[0].Column, a[0].Severity));
        var b = Locations.Find("  at res://player.gd:7", [dir], dir);
        Assert.Equal(7, b[0].Line);
        Assert.Empty(Locations.Find("nothing.cs(1,1)", [dir]));
        Directory.Delete(dir, true);
    }
}

public class CssClassTests
{
    [Fact]
    public void ExtractsSelectorsOnly()
    {
        var css = "/* .no */ .btn, .btn-primary:hover { margin: .5em; background: url(a.b.png) } @media (min-width:1px) { .col-md-6 { x: 1 } } .hover\\:bg-red{}";
        var names = CssClasses.Extract(css).ToList();
        Assert.Equal(["btn", "btn-primary", "col-md-6", "hover:bg-red"], names);
    }

    [Fact]
    public void DetectsClassAttribute()
    {
        Assert.Equal("bt", CssClasses.PartialInClassAttribute("<div class=\"row bt"));
        Assert.Null(CssClasses.PartialInClassAttribute("<div id=\"bt"));
        Assert.Equal("", CssClasses.PartialInClassAttribute("<a className='"));
    }
}

public class LspTests
{
    [Fact]
    public void AppliesEditsBackToFront()
    {
        var text = "int a=1;\r\nint b=2;\r\n";
        var edits = new[]
        {
            new LspTextEdit(new LspRange(new LspPosition(0, 5), new LspPosition(0, 6)), " = "),
            new LspTextEdit(new LspRange(new LspPosition(1, 4), new LspPosition(1, 5)), "bee"),
            new LspTextEdit(new LspRange(new LspPosition(1, 99), new LspPosition(1, 99)), " // end")
        };
        Assert.Equal("int a = 1;\r\nint bee=2; // end\r\n", LspClient.ApplyEdits(text, edits));
    }

    /// <summary>A tiny fake server on TCP: answers initialize and completion, publishes one diagnostic.</summary>
    [Fact]
    public async Task TalksToServer()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var s = client.GetStream();
            while (true)
            {
                var msg = await Read(s);
                if (msg is null) return;
                var method = msg.RootElement.TryGetProperty("method", out var m) ? m.GetString() : null;
                var id = msg.RootElement.TryGetProperty("id", out var i) ? i.GetInt64() : -1;
                if (method == "initialize")
                    await Write(s, $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"result\":{{\"capabilities\":{{\"completionProvider\":{{\"triggerCharacters\":[\".\"]}},\"hoverProvider\":true}}}}}}");
                else if (method == "textDocument/didOpen")
                    await Write(s, "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/publishDiagnostics\",\"params\":{\"uri\":\"file:///C:/x/a.gd\",\"diagnostics\":[{\"range\":{\"start\":{\"line\":1,\"character\":2},\"end\":{\"line\":1,\"character\":5}},\"severity\":2,\"message\":\"unused\"}]}}");
                else if (method == "textDocument/completion")
                    await Write(s, $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"result\":{{\"items\":[{{\"label\":\"print\",\"kind\":3,\"insertText\":\"print($1)\",\"insertTextFormat\":2}}]}}}}");
                else if (method == "textDocument/hover")
                    await Write(s, $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"result\":{{\"contents\":{{\"kind\":\"markdown\",\"value\":\"```gdscript\\nfunc print()\\n```\"}}}}}}");
            }
        });

        var spec = ServerCatalog.ForLanguage("gdscript")!;
        using var lsp = await LspClient.ConnectAsync(spec, "127.0.0.1", port, Path.GetTempPath());
        Assert.Equal(["."], lsp.CompletionTriggers);
        var diag = new TaskCompletionSource<IReadOnlyList<LspDiagnostic>>();
        lsp.DiagnosticsPublished += (_, d) => diag.TrySetResult(d);
        var file = Path.Combine(Path.GetTempPath(), "a.gd");
        await lsp.DidOpenAsync(file, "gdscript", 1, "x");
        var d = await diag.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(DiagnosticSeverity.Warning, d[0].Severity);
        var items = await lsp.CompletionAsync(file, new LspPosition(0, 1), ".", CancellationToken.None);
        Assert.True(items[0].IsSnippet && items[0].InsertText == "print($1)");
        Assert.Equal("func print()", await lsp.HoverAsync(file, new LspPosition(0, 0), CancellationToken.None));
        listener.Stop();
    }

    private static async Task<JsonDocument?> Read(Stream s)
    {
        var header = new StringBuilder();
        var one = new byte[1];
        while (!header.ToString().EndsWith("\r\n\r\n"))
        {
            if (await s.ReadAsync(one) == 0) return null;
            header.Append((char)one[0]);
        }

        var len = int.Parse(header.ToString().Split(':')[1].Trim());
        var body = new byte[len];
        await s.ReadExactlyAsync(body);
        return JsonDocument.Parse(body);
    }

    private static async Task Write(Stream s, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        await s.WriteAsync(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
        await s.WriteAsync(body);
    }
}

public class FoldingTests
{
    [Fact]
    public void BracesSkipStringsAndComments()
    {
        var text = "class A {\n  s = \"{\";\n  // }\n  void M() {\n  }\n}\n";
        var f = Folding.Compute(text, FoldingKind.Braces);
        Assert.Equal(2, f.Count);
        Assert.Equal(text.IndexOf('{') + 1, f[0].Start);
        Assert.Equal(text.LastIndexOf('}'), f[0].End);
    }

    [Fact]
    public void IndentationAndRegions()
    {
        var text = "func a():\n\tvar x = 1\n\n\treturn x\n# region Stuff\nvar y\n# endregion\n";
        var f = Folding.Compute(text, FoldingKind.Indentation);
        Assert.Contains(f, r => r.Start == text.IndexOf(":\n", StringComparison.Ordinal) + 1 && r.End == text.IndexOf("return x", StringComparison.Ordinal) + 8);
        Assert.Contains(f, r => r.IsRegion);
    }

    [Fact]
    public void Tags()
    {
        var text = "<div>\n  <br>\n  <p>x</p>\n  <ul>\n    <li>a</li>\n  </ul>\n</div>";
        var f = Folding.Compute(text, FoldingKind.Tags);
        Assert.Equal(2, f.Count);
    }
}

public class FuzzyTests
{
    [Fact]
    public void RanksNamesBeforePaths()
    {
        var exact = CodeNova.Core.Search.Fuzzy.Score("src/main.ts", "main.ts");
        var prefix = CodeNova.Core.Search.Fuzzy.Score("src/mainWindow.ts", "main");
        var path = CodeNova.Core.Search.Fuzzy.Score("main/other.ts", "main");
        var sub = CodeNova.Core.Search.Fuzzy.Score("src/MainWindowViewModel.cs", "mwvm");
        Assert.True(exact > prefix && prefix > path && path > sub && sub > 0);
        Assert.Equal(-1, CodeNova.Core.Search.Fuzzy.Score("abc.txt", "xyz"));
        Assert.True(CodeNova.Core.Search.Fuzzy.Score("src/app/main.ts", "app main") > 0);
    }
}

public class ReleaseTests
{
    [Fact]
    public void ParsesLatestRelease()
    {
        var json = """
            { "tag_name": "0.0.9", "name": "", "body": "Fixes", "html_url": "https://github.com/x/y/releases/tag/0.0.9", "draft": false,
              "assets": [ { "name": "codenova_v0.0.9.zip", "browser_download_url": "https://x/a.zip", "size": 10 },
                          { "name": "CodeNova-0.0.9-setup.exe", "browser_download_url": "https://x/s.exe", "size": 20 } ] }
            """;
        var r = CodeNova.Core.Updates.ReleaseInfo.Parse(json)!;
        Assert.Equal("0.0.9", r.Name);
        Assert.Equal("CodeNova-0.0.9-setup.exe", r.PreferredAsset!.Name);
        Assert.True(r.IsNewerThan("0.0.8"));
        Assert.False(r.IsNewerThan("0.0.9+abc123"));
        Assert.False(r.IsNewerThan("v0.1.0"));
        Assert.Equal(new Version(1, 2, 0, 0), CodeNova.Core.Updates.ReleaseInfo.ParseVersion("v1.2"));
    }
}

public class GitTests
{
    [Fact]
    public void ParsesStatus()
    {
        var root = Path.GetTempPath();
        var s = CodeNova.Core.Git.GitRepo.ParseStatus(root, "## main...origin/main [ahead 2, behind 1]\0 M src/a.cs\0A  b.txt\0R  new.cs\0old.cs\0?? c.md\0UU d.cs\0");
        Assert.Equal("main", s.Branch);
        Assert.Equal((2, 1), (s.Ahead, s.Behind));
        Assert.Equal(5, s.Files.Count);
        Assert.Equal(CodeNova.Core.Git.GitState.Modified, s.Files[0].State);
        Assert.True(s.Files[0].Unstaged && !s.Files[0].Staged);
        Assert.True(s.Files[1].Staged && s.Files[1].State == CodeNova.Core.Git.GitState.Added);
        Assert.Equal("new.cs", s.Files[2].RelativePath);
        Assert.Equal(CodeNova.Core.Git.GitState.Untracked, s.Files[3].State);
        Assert.Equal(CodeNova.Core.Git.GitState.Conflict, s.Files[4].State);
    }

    [Fact]
    public void DiffsLines()
    {
        var d = CodeNova.Core.Git.LineDiff.Compute("a\nb\nc\nd\ne", "a\nB\nc\nx\ny\nd");
        Assert.Equal(3, d.Count);
        Assert.Equal(new CodeNova.Core.Git.LineChange(CodeNova.Core.Git.LineChangeKind.Modified, 2, 1), d[0]);
        Assert.Equal(new CodeNova.Core.Git.LineChange(CodeNova.Core.Git.LineChangeKind.Added, 4, 2), d[1]);
        Assert.Equal(new CodeNova.Core.Git.LineChange(CodeNova.Core.Git.LineChangeKind.Deleted, 7, 0), d[2]);
    }
}

public class HtmlSourceTests
{
    [Fact]
    public void AnnotatesStartTagsOnly()
    {
        var html = "<!doctype html>\n<!-- <b> -->\n<div class=\"a>b\">\n  <p>x</p><script>if (a<b) {}</script>\n</div>";
        var r = HtmlSource.Annotate(html);
        Assert.Equal("<!doctype html>\n<!-- <b> -->\n<div data-cn-pos=\"3:1\" class=\"a>b\">\n  <p data-cn-pos=\"4:3\">x</p><script data-cn-pos=\"4:11\">if (a<b) {}</script>\n</div>", r);
    }
}

public class QueryTests
{
    [Fact]
    public void ParsesQueriesWithoutThrowing()
    {
        var q = LiveServer.ParseQuery("a=1&a=2&m=50%&x&t=hello+world%21");
        Assert.Equal("2", q["a"]);
        Assert.Equal("50%", q["m"]);
        Assert.Equal("", q["x"]);
        Assert.Equal("hello world!", q["t"]);
    }
}
