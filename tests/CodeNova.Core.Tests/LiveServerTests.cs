using System.Net.Http;
using CodeNova.Core.Web;

namespace CodeNova.Core.Tests;

public class LiveServerTests
{
    private static string TempSite()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cn-site-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "css"));
        File.WriteAllText(Path.Combine(dir, "index.html"), "<html><body><h1>Hi</h1></body></html>");
        File.WriteAllText(Path.Combine(dir, "css", "site.css"), "h1{color:red}");
        return dir;
    }

    [Fact]
    public void ResolveStaysInsideRoot()
    {
        var dir = TempSite();
        using var server = new LiveServer(dir);
        Assert.Equal(Path.Combine(dir, "index.html"), server.Resolve("/"));
        Assert.Null(server.Resolve("/../../Windows/win.ini"));
        Assert.Null(server.Resolve("/nope.html"));
        Directory.Delete(dir, true);
    }

    [Fact]
    public async Task RelaysPageConsole()
    {
        var dir = TempSite();
        using var server = new LiveServer(dir);
        var got = new TaskCompletionSource<(string, string)>();
        server.ConsoleMessage += (l, t) => got.TrySetResult((l, t));
        using var http = new HttpClient { BaseAddress = server.BaseUri };
        var src = Uri.EscapeDataString(new Uri(server.BaseUri, "css/site.css").ToString());
        await http.GetAsync($"/__codenova/log?l=warn&m={Uri.EscapeDataString("oops x")}&u={src}&n=3&c=4");
        var (level, text) = await got.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("warn", level);
        Assert.Equal("oops x  " + Path.Combine(dir, "css", "site.css") + ":3:4", text);
        Directory.Delete(dir, true);
    }

    [Fact]
    public void InjectsBeforeBody()
    {
        var html = LiveServer.Inject("<html><body>x</body></html>");
        Assert.True(html.IndexOf("live.js", StringComparison.Ordinal) < html.IndexOf("</body>", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ServesOverlayAndScript()
    {
        var dir = TempSite();
        using var server = new LiveServer(dir) { Overlay = p => p.EndsWith("site.css") ? "h1{color:blue}" : null };
        using var http = new HttpClient { BaseAddress = server.BaseUri };
        var page = await http.GetStringAsync("/");
        Assert.Contains("<h1 data-cn-pos=\"1:13\">Hi</h1>", page);
        Assert.Contains("/__codenova/live.js", page);
        Assert.Equal("h1{color:blue}", await http.GetStringAsync("/css/site.css"));
        Assert.Contains("EventSource", await http.GetStringAsync("/__codenova/live.js"));
        Assert.Equal(new Uri(server.BaseUri, "css/site.css"), server.UrlFor(Path.Combine(dir, "css", "site.css")));
        Directory.Delete(dir, true);
    }

    [Fact]
    public async Task PushesReloadEvents()
    {
        var dir = TempSite();
        using var server = new LiveServer(dir);
        using var http = new HttpClient { BaseAddress = server.BaseUri };
        using var response = await http.GetAsync(LiveServer.EventsPath, HttpCompletionOption.ResponseHeadersRead);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        for (var i = 0; i < 50 && server.ClientCount == 0; i++) await Task.Delay(20);
        server.NotifyChanged(Path.Combine(dir, "css", "site.css"));
        string? line;
        do line = await reader.ReadLineAsync(); while (line is not null && !line.StartsWith("data:"));
        Assert.Equal("data: css", line);
        Directory.Delete(dir, true);
    }
}
