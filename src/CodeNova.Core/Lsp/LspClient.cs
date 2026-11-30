using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeNova.Core.Lsp;

public enum DiagnosticSeverity
{
    Error = 1,
    Warning = 2,
    Information = 3,
    Hint = 4
}

/// <summary>0-based position (line, UTF-16 column) as in LSP.</summary>
public readonly record struct LspPosition(int Line, int Character);

public readonly record struct LspRange(LspPosition Start, LspPosition End);

public sealed record LspDiagnostic(LspRange Range, DiagnosticSeverity Severity, string Message, string? Source, string? Code);

public sealed record LspLocation(string Path, LspRange Range);

/// <summary>A completion proposal, already flattened for the editor.</summary>
public sealed record LspCompletion(string Label, int Kind, string? Detail, string? Documentation, string InsertText, bool IsSnippet, string FilterText, string SortText, LspRange? EditRange);

/// <summary>A symbol of a document (outline, go to symbol); <see cref="Depth"/> is the nesting level.</summary>
public sealed record LspSymbol(string Name, int Kind, string? Detail, LspRange Range, int Depth)
{
    /// <summary>Whole extent of the symbol (body included); null when unknown (pattern fallback, flat SymbolInformation without range).</summary>
    public LspRange? FullRange { get; init; }
}

public sealed record LspTextEdit(LspRange Range, string NewText);

public sealed record LspSignature(string Label, string? Documentation, int ActiveStart, int ActiveLength);

/// <summary>
/// Language Server Protocol client (stdio or TCP): initialize, full document sync, completion, hover, signature help,
/// definition and diagnostics. One client serves one workspace folder.
/// </summary>
public sealed partial class LspClient : IDisposable
{
    private readonly JsonRpc _rpc;
    private readonly Process? _process;
    private readonly TcpClient? _tcp;

    private LspClient(JsonRpc rpc, Process? process, TcpClient? tcp, string root, ServerSpec spec)
    {
        _rpc = rpc;
        _process = process;
        _tcp = tcp;
        Root = root;
        Spec = spec;
        _rpc.NotificationReceived += OnNotification;
        _rpc.Closed += reason => Closed?.Invoke(reason);
        _rpc.RequestHandler = OnServerRequest;
        _rpc.Start();
    }

    public ServerSpec Spec { get; }

    public string Root { get; }

    public bool IsOpen => _rpc.IsOpen;

    public IReadOnlyList<string> CompletionTriggers { get; private set; } = [];

    public IReadOnlyList<string> SignatureTriggers { get; private set; } = [];

    public bool SupportsHover { get; private set; }

    public bool SupportsDefinition { get; private set; }

    public bool SupportsSignatureHelp { get; private set; }

    public bool SupportsFormatting { get; private set; }

    public bool SupportsRename { get; private set; }

    public bool SupportsReferences { get; private set; }

    public bool SupportsSymbols { get; private set; }

    /// <summary>Diagnostics of one file (full path, list replaces the previous one); background thread.</summary>
    public event Action<string, IReadOnlyList<LspDiagnostic>>? DiagnosticsPublished;

    /// <summary>Server stderr / window/logMessage lines (for the output panel).</summary>
    public event Action<string>? Log;

    public event Action<string?>? Closed;

    // ------------------------------------------------------------------ start

    /// <summary>Starts a server process; .cmd/.bat launchers (npm) run through cmd.exe.</summary>
    public static async Task<LspClient> StartAsync(ServerSpec spec, string executable, string root, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = root
        };
        var ext = Path.GetExtension(executable).ToLowerInvariant();
        if (OperatingSystem.IsWindows() && ext is ".cmd" or ".bat")
        {
            psi.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            psi.ArgumentList.Add("/d");
            psi.ArgumentList.Add("/s");
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add(executable);
        }
        else
        {
            psi.FileName = executable;
        }

        foreach (var a in spec.Args) psi.ArgumentList.Add(a);
        var process = Process.Start(psi) ?? throw new LspException($"{spec.Name} could not be started.");
        var client = new LspClient(new JsonRpc(process.StandardOutput.BaseStream, process.StandardInput.BaseStream), process, null, root, spec);
        _ = Task.Run(async () =>
        {
            try
            {
                while (await process.StandardError.ReadLineAsync() is { } line) client.Log?.Invoke(line);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
            }
        });
        await client.InitializeAsync(ct);
        return client;
    }

    /// <summary>Connects to a server that listens on TCP (Godot's built-in GDScript language server).</summary>
    public static async Task<LspClient> ConnectAsync(ServerSpec spec, string host, int port, string root, CancellationToken ct = default)
    {
        var tcp = new TcpClient();
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            await tcp.ConnectAsync(host, port, timeout.Token);
        }

        var stream = tcp.GetStream();
        var client = new LspClient(new JsonRpc(stream, stream), null, tcp, root, spec);
        await client.InitializeAsync(ct);
        return client;
    }

    private async Task InitializeAsync(CancellationToken ct)
    {
        var rootUri = ToUri(Root);
        var parameters = new
        {
            processId = Environment.ProcessId,
            clientInfo = new { name = "CodeNova" },
            rootUri,
            rootPath = Root,
            workspaceFolders = new[] { new { uri = rootUri, name = Path.GetFileName(Root.TrimEnd('\\', '/')) } },
            capabilities = new
            {
                textDocument = new
                {
                    synchronization = new { didSave = true, dynamicRegistration = false },
                    completion = new
                    {
                        completionItem = new { snippetSupport = true, documentationFormat = new[] { "plaintext", "markdown" }, insertReplaceSupport = false },
                        contextSupport = true
                    },
                    hover = new { contentFormat = new[] { "plaintext", "markdown" } },
                    signatureHelp = new { signatureInformation = new { documentationFormat = new[] { "plaintext", "markdown" }, parameterInformation = new { labelOffsetSupport = true } } },
                    definition = new { linkSupport = false },
                    references = new { },
                    formatting = new { },
                    rename = new { prepareSupport = false },
                    documentSymbol = new { hierarchicalDocumentSymbolSupport = true },
                    publishDiagnostics = new { relatedInformation = false }
                },
                workspace = new { workspaceFolders = true, configuration = true }
            },
            initializationOptions = Spec.InitializationOptions
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var result = await _rpc.RequestAsync("initialize", parameters, timeout.Token);
        if (result is { } r && r.TryGetProperty("capabilities", out var caps))
        {
            if (caps.TryGetProperty("completionProvider", out var cp) && cp.ValueKind == JsonValueKind.Object && cp.TryGetProperty("triggerCharacters", out var tc))
                CompletionTriggers = [.. tc.EnumerateArray().Select(e => e.GetString() ?? "").Where(s => s.Length > 0)];
            if (caps.TryGetProperty("signatureHelpProvider", out var sp) && sp.ValueKind == JsonValueKind.Object)
            {
                SupportsSignatureHelp = true;
                if (sp.TryGetProperty("triggerCharacters", out var st)) SignatureTriggers = [.. st.EnumerateArray().Select(e => e.GetString() ?? "").Where(s => s.Length > 0)];
            }

            SupportsHover = caps.TryGetProperty("hoverProvider", out var hp) && hp.ValueKind is JsonValueKind.True or JsonValueKind.Object;
            SupportsDefinition = caps.TryGetProperty("definitionProvider", out var dp) && dp.ValueKind is JsonValueKind.True or JsonValueKind.Object;
            static bool Has(JsonElement c, string name) => c.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.Object;
            SupportsFormatting = Has(caps, "documentFormattingProvider");
            SupportsRename = Has(caps, "renameProvider");
            SupportsReferences = Has(caps, "referencesProvider");
            SupportsSymbols = Has(caps, "documentSymbolProvider");
        }

        await _rpc.NotifyAsync("initialized", new { });
    }

    private object? OnServerRequest(string method, JsonElement parameters) => method switch
    {
        // One empty settings object per requested item.
        "workspace/configuration" => parameters.TryGetProperty("items", out var items) ? items.EnumerateArray().Select(_ => (object?)null).ToArray() : Array.Empty<object?>(),
        "workspace/workspaceFolders" => new[] { new { uri = ToUri(Root), name = Path.GetFileName(Root.TrimEnd('\\', '/')) } },
        _ => null
    };

    private void OnNotification(string method, JsonElement p)
    {
        switch (method)
        {
            case "textDocument/publishDiagnostics":
                if (!p.TryGetProperty("uri", out var u) || u.GetString() is not { } uri) return;
                var list = new List<LspDiagnostic>();
                if (p.TryGetProperty("diagnostics", out var ds))
                {
                    foreach (var d in ds.EnumerateArray())
                    {
                        list.Add(new LspDiagnostic(ReadRange(d.GetProperty("range")),
                            d.TryGetProperty("severity", out var sev) && sev.TryGetInt32(out var s) ? (DiagnosticSeverity)s : DiagnosticSeverity.Error,
                            d.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "",
                            d.TryGetProperty("source", out var src) ? src.GetString() : null,
                            d.TryGetProperty("code", out var code) ? code.ToString() : null));
                    }
                }

                DiagnosticsPublished?.Invoke(FromUri(uri), list);
                break;
            case "window/logMessage" or "window/showMessage":
                if (p.TryGetProperty("message", out var msg)) Log?.Invoke(msg.GetString() ?? "");
                break;
        }
    }

    // ------------------------------------------------------------------ documents

    public Task DidOpenAsync(string path, string languageId, int version, string text) =>
        _rpc.NotifyAsync("textDocument/didOpen", new { textDocument = new { uri = ToUri(path), languageId, version, text } });

    /// <summary>Full-text sync: simple and robust (the editor sends after a short pause, not per keystroke).</summary>
    public Task DidChangeAsync(string path, int version, string text) =>
        _rpc.NotifyAsync("textDocument/didChange", new { textDocument = new { uri = ToUri(path), version }, contentChanges = new[] { new { text } } });

    public Task DidSaveAsync(string path) => _rpc.NotifyAsync("textDocument/didSave", new { textDocument = new { uri = ToUri(path) } });

    public Task DidCloseAsync(string path) => _rpc.NotifyAsync("textDocument/didClose", new { textDocument = new { uri = ToUri(path) } });

    private static object Doc(string path, LspPosition pos) => new { textDocument = new { uri = ToUri(path) }, position = new { line = pos.Line, character = pos.Character } };

    public async Task<IReadOnlyList<LspCompletion>> CompletionAsync(string path, LspPosition pos, string? triggerCharacter, CancellationToken ct)
    {
        var p = new
        {
            textDocument = new { uri = ToUri(path) },
            position = new { line = pos.Line, character = pos.Character },
            context = triggerCharacter is null ? (object)new { triggerKind = 1 } : new { triggerKind = 2, triggerCharacter }
        };
        var result = await _rpc.RequestAsync("textDocument/completion", p, ct);
        if (result is not { } r) return [];
        var items = r.ValueKind == JsonValueKind.Array ? r : r.TryGetProperty("items", out var it) ? it : default;
        if (items.ValueKind != JsonValueKind.Array) return [];
        var list = new List<LspCompletion>();
        foreach (var i in items.EnumerateArray())
        {
            var label = i.TryGetProperty("label", out var l) ? l.GetString() ?? "" : "";
            if (label.Length == 0) continue;
            LspRange? range = null;
            var insert = i.TryGetProperty("insertText", out var ins) ? ins.GetString() ?? label : label;
            if (i.TryGetProperty("textEdit", out var te) && te.ValueKind == JsonValueKind.Object)
            {
                insert = te.TryGetProperty("newText", out var nt) ? nt.GetString() ?? insert : insert;
                if (te.TryGetProperty("range", out var rr)) range = ReadRange(rr);
                else if (te.TryGetProperty("replace", out var rep)) range = ReadRange(rep);
            }

            list.Add(new LspCompletion(
                label,
                i.TryGetProperty("kind", out var k) && k.TryGetInt32(out var kind) ? kind : 1,
                i.TryGetProperty("detail", out var det) ? det.GetString() : null,
                i.TryGetProperty("documentation", out var doc) ? Markup(doc) : null,
                insert,
                i.TryGetProperty("insertTextFormat", out var f) && f.TryGetInt32(out var fmt) && fmt == 2,
                i.TryGetProperty("filterText", out var ft) ? ft.GetString() ?? label : label,
                i.TryGetProperty("sortText", out var st) ? st.GetString() ?? label : label,
                range));
        }

        return list;
    }

    public async Task<string?> HoverAsync(string path, LspPosition pos, CancellationToken ct)
    {
        if (!SupportsHover) return null;
        var result = await _rpc.RequestAsync("textDocument/hover", Doc(path, pos), ct);
        if (result is not { } r || !r.TryGetProperty("contents", out var contents)) return null;
        var text = Markup(contents);
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    public async Task<LspSignature?> SignatureHelpAsync(string path, LspPosition pos, CancellationToken ct)
    {
        if (!SupportsSignatureHelp) return null;
        var result = await _rpc.RequestAsync("textDocument/signatureHelp", Doc(path, pos), ct);
        if (result is not { } r || !r.TryGetProperty("signatures", out var sigs) || sigs.GetArrayLength() == 0) return null;
        var active = r.TryGetProperty("activeSignature", out var a) && a.TryGetInt32(out var ai) ? Math.Clamp(ai, 0, sigs.GetArrayLength() - 1) : 0;
        var sig = sigs[active];
        var label = sig.GetProperty("label").GetString() ?? "";
        var doc = sig.TryGetProperty("documentation", out var d) ? Markup(d) : null;
        var activeParam = r.TryGetProperty("activeParameter", out var ap) && ap.TryGetInt32(out var api) ? api
            : sig.TryGetProperty("activeParameter", out var sap) && sap.TryGetInt32(out var sapi) ? sapi : 0;
        int start = 0, length = 0;
        if (sig.TryGetProperty("parameters", out var ps) && activeParam >= 0 && activeParam < ps.GetArrayLength())
        {
            var pl = ps[activeParam].GetProperty("label");
            if (pl.ValueKind == JsonValueKind.Array && pl.GetArrayLength() == 2)
            {
                start = pl[0].GetInt32();
                length = pl[1].GetInt32() - start;
            }
            else if (pl.GetString() is { Length: > 0 } s)
            {
                start = Math.Max(0, label.IndexOf(s, StringComparison.Ordinal));
                length = start >= 0 ? s.Length : 0;
            }
        }

        return new LspSignature(label, doc, start, length);
    }

    public async Task<IReadOnlyList<LspLocation>> DefinitionAsync(string path, LspPosition pos, CancellationToken ct)
    {
        if (!SupportsDefinition) return [];
        var result = await _rpc.RequestAsync("textDocument/definition", Doc(path, pos), ct);
        if (result is not { } r) return [];
        var list = new List<LspLocation>();
        void Add(JsonElement loc)
        {
            var uri = loc.TryGetProperty("uri", out var u) ? u.GetString() : loc.TryGetProperty("targetUri", out var tu) ? tu.GetString() : null;
            var range = loc.TryGetProperty("range", out var rr) ? rr : loc.TryGetProperty("targetSelectionRange", out var tr) ? tr : default;
            if (uri is not null && range.ValueKind == JsonValueKind.Object) list.Add(new LspLocation(FromUri(uri), ReadRange(range)));
        }

        if (r.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in r.EnumerateArray()) Add(l);
        }
        else if (r.ValueKind == JsonValueKind.Object)
        {
            Add(r);
        }

        return list;
    }

    public async Task<IReadOnlyList<LspLocation>> ReferencesAsync(string path, LspPosition pos, CancellationToken ct)
    {
        if (!SupportsReferences) return [];
        var p = new { textDocument = new { uri = ToUri(path) }, position = new { line = pos.Line, character = pos.Character }, context = new { includeDeclaration = true } };
        var result = await _rpc.RequestAsync("textDocument/references", p, ct);
        var list = new List<LspLocation>();
        if (result is { ValueKind: JsonValueKind.Array } r)
        {
            foreach (var l in r.EnumerateArray())
            {
                if (l.TryGetProperty("uri", out var u) && u.GetString() is { } uri && l.TryGetProperty("range", out var range))
                    list.Add(new LspLocation(FromUri(uri), ReadRange(range)));
            }
        }

        return list;
    }

    /// <summary>Outline of a document, flattened in document order (hierarchical DocumentSymbol or flat SymbolInformation).</summary>
    public async Task<IReadOnlyList<LspSymbol>> DocumentSymbolsAsync(string path, CancellationToken ct)
    {
        if (!SupportsSymbols) return [];
        var result = await _rpc.RequestAsync("textDocument/documentSymbol", new { textDocument = new { uri = ToUri(path) } }, ct);
        var list = new List<LspSymbol>();
        void Walk(JsonElement items, int depth)
        {
            foreach (var s in items.EnumerateArray())
            {
                var name = s.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var kind = s.TryGetProperty("kind", out var k) && k.TryGetInt32(out var ki) ? ki : 0;
                var detail = s.TryGetProperty("detail", out var d) ? d.GetString() : s.TryGetProperty("containerName", out var cn) ? cn.GetString() : null;
                JsonElement range = default, full = default;
                if (s.TryGetProperty("range", out var rr)) full = rr;
                else if (s.TryGetProperty("location", out var loc) && loc.TryGetProperty("range", out var lr)) full = lr;
                range = s.TryGetProperty("selectionRange", out var sr) ? sr : full;
                if (range.ValueKind == JsonValueKind.Object)
                    list.Add(new LspSymbol(name, kind, detail, ReadRange(range), depth) { FullRange = full.ValueKind == JsonValueKind.Object ? ReadRange(full) : null });
                if (s.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array) Walk(children, depth + 1);
            }
        }

        if (result is { ValueKind: JsonValueKind.Array } r) Walk(r, 0);
        return list.OrderBy(x => x.Range.Start.Line).ThenBy(x => x.Range.Start.Character).ToList();
    }

    public async Task<IReadOnlyList<LspTextEdit>> FormattingAsync(string path, int tabSize, bool insertSpaces, CancellationToken ct)
    {
        if (!SupportsFormatting) return [];
        var result = await _rpc.RequestAsync("textDocument/formatting", new { textDocument = new { uri = ToUri(path) }, options = new { tabSize, insertSpaces } }, ct);
        return result is { ValueKind: JsonValueKind.Array } r ? ReadEdits(r) : [];
    }

    /// <summary>Rename: file → edits (from "changes" or "documentChanges").</summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<LspTextEdit>>> RenameAsync(string path, LspPosition pos, string newName, CancellationToken ct)
    {
        var map = new Dictionary<string, IReadOnlyList<LspTextEdit>>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (!SupportsRename) return map;
        var p = new { textDocument = new { uri = ToUri(path) }, position = new { line = pos.Line, character = pos.Character }, newName };
        var result = await _rpc.RequestAsync("textDocument/rename", p, ct);
        if (result is not { ValueKind: JsonValueKind.Object } r) return map;
        if (r.TryGetProperty("documentChanges", out var dc) && dc.ValueKind == JsonValueKind.Array)
        {
            foreach (var change in dc.EnumerateArray())
            {
                if (change.TryGetProperty("textDocument", out var td) && td.TryGetProperty("uri", out var u) && u.GetString() is { } uri &&
                    change.TryGetProperty("edits", out var edits))
                    map[FromUri(uri)] = ReadEdits(edits);
            }
        }
        else if (r.TryGetProperty("changes", out var changes) && changes.ValueKind == JsonValueKind.Object)
        {
            foreach (var file in changes.EnumerateObject()) map[FromUri(file.Name)] = ReadEdits(file.Value);
        }

        return map;
    }

    private static List<LspTextEdit> ReadEdits(JsonElement edits) =>
        edits.EnumerateArray()
            .Where(e => e.TryGetProperty("range", out _))
            .Select(e => new LspTextEdit(ReadRange(e.GetProperty("range")), e.TryGetProperty("newText", out var t) ? t.GetString() ?? "" : ""))
            .ToList();

    /// <summary>Applies edits to a text (offsets from line/character; applied back to front so earlier offsets stay valid).</summary>
    public static string ApplyEdits(string text, IEnumerable<LspTextEdit> edits)
    {
        var lineStarts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') lineStarts.Add(i + 1);
        }

        int Offset(LspPosition p)
        {
            if (p.Line >= lineStarts.Count) return text.Length;
            var start = lineStarts[p.Line];
            var end = p.Line + 1 < lineStarts.Count ? lineStarts[p.Line + 1] - 1 : text.Length;
            if (end > start && text[end - 1] == '\r') end--;
            return Math.Min(start + p.Character, Math.Max(start, end));
        }

        var sb = new System.Text.StringBuilder(text);
        foreach (var (s, e, t) in edits.Select(x => (Offset(x.Range.Start), Offset(x.Range.End), x.NewText)).OrderByDescending(x => x.Item1).ThenByDescending(x => x.Item2))
        {
            sb.Remove(s, Math.Max(0, e - s));
            sb.Insert(s, t);
        }

        return sb.ToString();
    }

    // ------------------------------------------------------------------ helpers

    private static LspRange ReadRange(JsonElement r) => new(ReadPos(r.GetProperty("start")), ReadPos(r.GetProperty("end")));

    private static LspPosition ReadPos(JsonElement p) => new(p.GetProperty("line").GetInt32(), p.GetProperty("character").GetInt32());

    /// <summary>MarkupContent / MarkedString / string / array → plain text (markdown kept readable).</summary>
    internal static string Markup(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.String:
                return StripMarkdown(e.GetString() ?? "");
            case JsonValueKind.Object:
                if (e.TryGetProperty("value", out var v)) return e.TryGetProperty("kind", out var k) && k.GetString() == "plaintext" ? v.GetString() ?? "" : StripMarkdown(v.GetString() ?? "");
                return "";
            case JsonValueKind.Array:
                return string.Join("\n\n", e.EnumerateArray().Select(Markup).Where(s => s.Length > 0));
            default:
                return "";
        }
    }

    [GeneratedRegex(@"```[a-zA-Z0-9_+-]*\r?\n?|```")]
    private static partial Regex Fences();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")]
    private static partial Regex Links();

    internal static string StripMarkdown(string md)
    {
        var s = Fences().Replace(md, "");
        s = Links().Replace(s, "$1");
        s = s.Replace("**", "").Replace("\\_", "_").Replace("&nbsp;", " ");
        return s.Trim();
    }

    public static string ToUri(string path) => new Uri(Path.GetFullPath(path)).AbsoluteUri;

    public static string FromUri(string uri)
    {
        try
        {
            var u = new Uri(uri);
            return u.IsFile ? Path.GetFullPath(u.LocalPath) : uri;
        }
        catch (UriFormatException)
        {
            return uri;
        }
    }

    public async Task ShutdownAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await _rpc.RequestAsync("shutdown", null, timeout.Token);
            await _rpc.NotifyAsync("exit", null);
        }
        catch (Exception ex) when (ex is LspException or OperationCanceledException or IOException)
        {
        }

        Dispose();
    }

    public void Dispose()
    {
        _rpc.Dispose();
        _tcp?.Dispose();
        try
        {
            if (_process is { HasExited: false } p) p.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
        }

        _process?.Dispose();
    }
}
