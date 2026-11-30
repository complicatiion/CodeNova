using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CodeNova.Core.Web;

/// <summary>
/// Small static web server for the live preview: serves one folder on 127.0.0.1 (random free port, no admin rights,
/// not reachable from the network), injects a reload script into HTML pages and pushes changes over Server-Sent Events.
/// <para>
/// Live edit: <see cref="Overlay"/> returns the current editor text of a file (unsaved changes included), so the preview
/// shows what is typed before it is saved. CSS changes swap only the stylesheets; everything else reloads the page and
/// restores the scroll position.
/// </para>
/// </summary>
public sealed class LiveServer : IDisposable
{
    public const string EventsPath = "/__codenova/events";
    private const string ClientPath = "/__codenova/live.js";
    public const string LogPath = "/__codenova/log";

    /// <summary>console.log / warn / error and uncaught errors of a previewed page: level, text (with "file:line:col" when known).</summary>
    public event Action<string, string>? ConsoleMessage;

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<StreamWriter> _clients = [];
    private readonly object _lock = new();

    public LiveServer(string root)
    {
        Root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoop);
    }

    /// <summary>Served folder (with trailing separator).</summary>
    public string Root { get; }

    public int Port { get; }

    public Uri BaseUri => new($"http://127.0.0.1:{Port}/");

    /// <summary>Unsaved text of an open document for a full path, or null to read the file from disk.</summary>
    public Func<string, string?>? Overlay { get; set; }

    /// <summary>Marks HTML elements with their source position for Alt+click → source (<see cref="HtmlSource"/>).</summary>
    public bool AnnotateSource { get; set; } = true;

    public const string GotoPath = "/__codenova/goto";

    /// <summary>Alt+click in the preview: file, line, column of the clicked element.</summary>
    public event Action<string, int, int>? GotoRequested;

    public int ClientCount
    {
        get
        {
            lock (_lock) return _clients.Count;
        }
    }

    public bool Contains(string fullPath) => Path.GetFullPath(fullPath).StartsWith(Root, StringComparison.OrdinalIgnoreCase);

    /// <summary>URL of a file under the root (null when it is outside).</summary>
    public Uri? UrlFor(string fullPath)
    {
        if (!Contains(fullPath)) return null;
        var rel = Path.GetRelativePath(Root, fullPath).Replace('\\', '/');
        return new Uri(BaseUri, string.Join('/', rel.Split('/').Select(Uri.EscapeDataString)));
    }

    /// <summary>Tells every open preview that a file changed: CSS is swapped in place, anything else reloads the page.</summary>
    public void NotifyChanged(string fullPath)
    {
        var ext = Path.GetExtension(fullPath).ToLowerInvariant();
        Send(ext is ".css" ? "css" : "reload");
    }

    public void Send(string message)
    {
        List<StreamWriter> clients;
        lock (_lock) clients = [.. _clients];
        foreach (var c in clients)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await c.WriteAsync($"data: {message}\n\n");
                    await c.FlushAsync();
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
                {
                    lock (_lock) _clients.Remove(c);
                }
            });
        }
    }

    private async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                break;
            }

            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        var keepOpen = false;
        try
        {
            var stream = client.GetStream();
            var (method, target) = await ReadRequestAsync(stream);
            if (method is null || target is null) return;
            var path = Uri.UnescapeDataString(target.Split('?', 2)[0]);

            if (method is not ("GET" or "HEAD"))
            {
                await WriteAsync(stream, 405, "text/plain", "Method not allowed"u8.ToArray(), method);
                return;
            }

            if (path == GotoPath)
            {
                HandleGoto(target);
                await WriteAsync(stream, 200, "text/plain", [], method);
                return;
            }

            if (path == LogPath)
            {
                HandleLog(target);
                await WriteAsync(stream, 200, "text/plain", [], method);
                return;
            }

            if (path == EventsPath)
            {
                keepOpen = true;
                await OpenEventStreamAsync(client, stream);
                return;
            }

            if (path == ClientPath)
            {
                await WriteAsync(stream, 200, "text/javascript; charset=utf-8", Encoding.UTF8.GetBytes(ClientScript), method);
                return;
            }

            var file = Resolve(path);
            if (file is null)
            {
                await WriteAsync(stream, 404, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(Inject("<!doctype html><title>404</title><h1>404 – not found</h1><p>" + WebUtility.HtmlEncode(path) + "</p>")), method);
                return;
            }

            if (Directory.Exists(file))
            {
                await WriteAsync(stream, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(Inject(Listing(file, path))), method);
                return;
            }

            var type = MimeTypes.For(file);
            byte[] body;
            var overlay = Overlay?.Invoke(file);
            if (type.StartsWith("text/html", StringComparison.Ordinal))
            {
                var html = overlay ?? Text.TextFile.Load(file).Text;
                if (AnnotateSource && html.Length < 4_000_000) html = HtmlSource.Annotate(html);
                body = Encoding.UTF8.GetBytes(Inject(html));
                type = "text/html; charset=utf-8";
            }
            else if (overlay is not null)
            {
                body = Encoding.UTF8.GetBytes(overlay);
                if (type.StartsWith("text/", StringComparison.Ordinal) || type.Contains("javascript") || type.Contains("json")) type = type.Split(';')[0] + "; charset=utf-8";
            }
            else
            {
                body = await File.ReadAllBytesAsync(file);
            }

            await WriteAsync(stream, 200, type, body, method);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Client went away or file locked: nothing to do.
        }
        finally
        {
            if (!keepOpen) client.Dispose();
        }
    }

    /// <summary>Maps a URL path to a file or folder below the root; null for anything outside (no ../ escapes).</summary>
    internal string? Resolve(string urlPath)
    {
        var rel = urlPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(Root, rel));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        if (!(full + Path.DirectorySeparatorChar).StartsWith(Root, StringComparison.OrdinalIgnoreCase) && !full.StartsWith(Root, StringComparison.OrdinalIgnoreCase)) return null;
        if (Directory.Exists(full))
        {
            foreach (var index in new[] { "index.html", "index.htm" })
            {
                var candidate = Path.Combine(full, index);
                if (File.Exists(candidate)) return candidate;
            }

            return full;
        }

        return File.Exists(full) ? full : null;
    }

    private string Listing(string dir, string urlPath)
    {
        var sb = new StringBuilder("<!doctype html><meta charset=utf-8><title>Index</title><style>body{font:14px system-ui;margin:2em}a{display:block;padding:2px 0}</style>");
        sb.Append("<h2>").Append(WebUtility.HtmlEncode(urlPath)).Append("</h2>");
        var prefix = urlPath.EndsWith('/') ? urlPath : urlPath + "/";
        try
        {
            foreach (var d in Directory.EnumerateDirectories(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                sb.Append("<a href=\"").Append(prefix).Append(Uri.EscapeDataString(Path.GetFileName(d))).Append("/\">📁 ").Append(WebUtility.HtmlEncode(Path.GetFileName(d))).Append("</a>");
            foreach (var f in Directory.EnumerateFiles(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                sb.Append("<a href=\"").Append(prefix).Append(Uri.EscapeDataString(Path.GetFileName(f))).Append("\">").Append(WebUtility.HtmlEncode(Path.GetFileName(f))).Append("</a>");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return sb.ToString();
    }

    /// <summary>Adds the live script before &lt;/body&gt; (or at the end).</summary>
    internal static string Inject(string html)
    {
        const string tag = "<script src=\"" + ClientPath + "\"></script>";
        var i = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return i >= 0 ? html.Insert(i, tag) : html + tag;
    }

    private async Task OpenEventStreamAsync(TcpClient client, NetworkStream stream)
    {
        var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n" };
        await writer.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-cache\r\nConnection: keep-alive\r\nAccess-Control-Allow-Origin: *\r\n\r\nretry: 1000\n\n");
        await writer.FlushAsync();
        lock (_lock) _clients.Add(writer);

        // Keep-alive comment every 20 s; a failed write removes the client.
        _ = Task.Run(async () =>
        {
            try
            {
                while (!_cts.IsCancellationRequested && client.Connected)
                {
                    await Task.Delay(20_000, _cts.Token);
                    await writer.WriteAsync(": ping\n\n");
                    await writer.FlushAsync();
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
            {
            }
            finally
            {
                lock (_lock) _clients.Remove(writer);
                client.Dispose();
            }
        });
    }

    /// <summary>Query string → values; repeated keys: last wins, broken %-escapes are kept as they are (never throws).</summary>
    internal static Dictionary<string, string> ParseQuery(string query)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            var raw = kv.Length > 1 ? kv[1].Replace('+', ' ') : "";
            string value;
            try
            {
                value = Uri.UnescapeDataString(raw);
            }
            catch (UriFormatException)
            {
                value = raw;
            }

            values[kv[0]] = value;
        }

        return values;
    }

    /// <summary>?p=page path&amp;l=line&amp;c=column → the served HTML file of that page.</summary>
    private void HandleGoto(string target)
    {
        var query = target.Contains('?') ? target[(target.IndexOf('?') + 1)..] : "";
        var values = ParseQuery(query);
        if (!values.TryGetValue("p", out var page) || Resolve(page) is not { } file) return;
        _ = int.TryParse(values.GetValueOrDefault("l"), out var line);
        _ = int.TryParse(values.GetValueOrDefault("c"), out var col);
        GotoRequested?.Invoke(file, Math.Max(1, line), Math.Max(1, col));
    }

    /// <summary>?l=level&amp;m=message&amp;u=script url&amp;n=line&amp;c=column – the script URL becomes a file path of the served folder.</summary>
    private void HandleLog(string target)
    {
        var query = target.Contains('?') ? target[(target.IndexOf('?') + 1)..] : "";
        var values = ParseQuery(query);
        var level = values.GetValueOrDefault("l", "log");
        var text = values.GetValueOrDefault("m", "");
        if (text.Length > 4000) text = text[..4000] + "…";
        if (values.TryGetValue("u", out var url) && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Port == Port)
        {
            var rel = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            var file = Path.GetFullPath(Path.Combine(Root, rel));
            if (file.StartsWith(Root, StringComparison.OrdinalIgnoreCase))
                text += $"  {file}:{values.GetValueOrDefault("n", "1")}:{values.GetValueOrDefault("c", "1")}";
        }

        ConsoleMessage?.Invoke(level, text);
    }

    private static async Task<(string? Method, string? Target)> ReadRequestAsync(NetworkStream stream)
    {
        // Request line and headers (bodies are not used: GET/HEAD only).
        var buffer = new byte[8192];
        var total = 0;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (total < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(total), timeout.Token);
            if (n == 0) break;
            total += n;
            if (buffer.AsSpan(0, total).IndexOf("\r\n\r\n"u8) >= 0) break;
        }

        var head = Encoding.ASCII.GetString(buffer, 0, total);
        var line = head.Split("\r\n", 2)[0].Split(' ');
        return line.Length >= 2 ? (line[0], line[1]) : (null, null);
    }

    private static async Task WriteAsync(NetworkStream stream, int status, string type, byte[] body, string method)
    {
        var reason = status switch { 200 => "OK", 404 => "Not Found", 405 => "Method Not Allowed", _ => "Error" };
        var header = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
        if (method != "HEAD") await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    /// <summary>Browser side: reload with scroll restore, or swap stylesheets without reloading.</summary>
    private const string ClientScript = """
        (function () {
          var key = 'codenova-scroll:' + location.pathname;
          try {
            var saved = sessionStorage.getItem(key);
            if (saved) { var p = saved.split(','); window.addEventListener('load', function () { window.scrollTo(+p[0], +p[1]); }); sessionStorage.removeItem(key); }
          } catch (e) { }
          function reload() {
            try { sessionStorage.setItem(key, window.scrollX + ',' + window.scrollY); } catch (e) { }
            location.reload();
          }
          function swapCss() {
            var links = document.querySelectorAll('link[rel~="stylesheet"]');
            if (links.length === 0) { reload(); return; }
            links.forEach(function (l) {
              var url = new URL(l.href, location.href);
              if (url.origin !== location.origin) return;
              url.searchParams.set('_cn', Date.now());
              var next = l.cloneNode();
              next.href = url.toString();
              next.onload = function () { l.remove(); };
              l.after(next);
            });
          }
          // Console of the page → CodeNova's Output panel.
          function send(level, text, url, line, col) {
            try {
              var q = '?l=' + level + '&m=' + encodeURIComponent(String(text).slice(0, 4000));
              if (url) q += '&u=' + encodeURIComponent(url) + '&n=' + (line || 1) + '&c=' + (col || 1);
              fetch('/__codenova/log' + q, { keepalive: true, cache: 'no-store' }).catch(function () { });
            } catch (e) { }
          }
          function fmt(args) {
            return Array.prototype.map.call(args, function (a) {
              if (a instanceof Error) return a.stack || a.message;
              if (typeof a === 'object') { try { return JSON.stringify(a); } catch (e) { return String(a); } }
              return String(a);
            }).join(' ');
          }
          ['log', 'info', 'warn', 'error', 'debug'].forEach(function (level) {
            var original = console[level];
            console[level] = function () { send(level, fmt(arguments)); return original.apply(console, arguments); };
          });
          window.addEventListener('error', function (e) { send('error', e.message, e.filename, e.lineno, e.colno); });
          window.addEventListener('unhandledrejection', function (e) { send('error', 'Unhandled promise rejection: ' + fmt([e.reason])); });
          // Alt+click on an element opens its source in CodeNova (outline while Alt is held).
          var marked = null;
          function mark(el) {
            if (marked === el) return;
            if (marked) { marked.style.outline = marked.__cnOutline || ''; marked.style.outlineOffset = marked.__cnOffset || ''; }
            marked = el;
            if (el) { el.__cnOutline = el.style.outline; el.__cnOffset = el.style.outlineOffset; el.style.outline = '2px solid #22d3ee'; el.style.outlineOffset = '-2px'; }
          }
          document.addEventListener('mousemove', function (e) {
            mark(e.altKey && e.target.closest ? e.target.closest('[data-cn-pos]') : null);
          }, true);
          document.addEventListener('keyup', function (e) { if (e.key === 'Alt') mark(null); }, true);
          document.addEventListener('click', function (e) {
            if (!e.altKey || !e.target.closest) return;
            var el = e.target.closest('[data-cn-pos]');
            if (!el) return;
            e.preventDefault(); e.stopPropagation();
            var pos = el.getAttribute('data-cn-pos').split(':');
            fetch('/__codenova/goto?p=' + encodeURIComponent(location.pathname) + '&l=' + pos[0] + '&c=' + pos[1], { cache: 'no-store' }).catch(function () { });
            mark(null);
          }, true);
          var es = new EventSource('/__codenova/events');
          es.onmessage = function (e) { if (e.data === 'css') swapCss(); else if (e.data === 'reload') reload(); };
        })();
        """;

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            _listener.Stop();
        }
        catch (SocketException)
        {
        }

        List<StreamWriter> clients;
        lock (_lock)
        {
            clients = [.. _clients];
            _clients.Clear();
        }

        foreach (var c in clients)
        {
            try
            {
                c.Dispose();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
            }
        }

        _cts.Dispose();
    }
}

/// <summary>Content types for the preview server.</summary>
public static class MimeTypes
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html", [".htm"] = "text/html", [".css"] = "text/css", [".js"] = "text/javascript", [".mjs"] = "text/javascript",
        [".json"] = "application/json", [".map"] = "application/json", [".svg"] = "image/svg+xml", [".png"] = "image/png", [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp", [".avif"] = "image/avif", [".ico"] = "image/x-icon",
        [".woff"] = "font/woff", [".woff2"] = "font/woff2", [".ttf"] = "font/ttf", [".otf"] = "font/otf", [".txt"] = "text/plain",
        [".xml"] = "application/xml", [".wasm"] = "application/wasm", [".mp4"] = "video/mp4", [".webm"] = "video/webm", [".mp3"] = "audio/mpeg",
        [".wav"] = "audio/wav", [".pdf"] = "application/pdf", [".md"] = "text/plain"
    };

    public static string For(string path) => Map.GetValueOrDefault(Path.GetExtension(path), "application/octet-stream");
}
