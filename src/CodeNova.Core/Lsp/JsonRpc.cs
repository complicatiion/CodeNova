using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CodeNova.Core.Lsp;

/// <summary>
/// JSON-RPC 2.0 over a byte stream with LSP framing (<c>Content-Length</c> header). Requests from the server
/// (configuration, capability registration, progress) are answered by <see cref="RequestHandler"/> (default: null).
/// </summary>
public sealed class JsonRpc : IDisposable
{
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement?>> _pending = new();
    private readonly CancellationTokenSource _cts = new();
    private long _nextId;
    private int _closed;

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    /// <param name="input">Stream the server writes to (its stdout / socket).</param>
    /// <param name="output">Stream the server reads from (its stdin / socket).</param>
    public JsonRpc(Stream input, Stream output)
    {
        _input = input;
        _output = output;
    }

    /// <summary>Notification from the server (method, params); raised on a background thread.</summary>
    public event Action<string, JsonElement>? NotificationReceived;

    /// <summary>Connection lost (null = closed normally).</summary>
    public event Action<string?>? Closed;

    /// <summary>Answers requests the server sends to the client.</summary>
    public Func<string, JsonElement, object?>? RequestHandler { get; set; }

    public bool IsOpen => _closed == 0;

    public void Start() => _ = Task.Run(ReadLoopAsync);

    public async Task<JsonElement?> RequestAsync(string method, object? parameters, CancellationToken ct = default)
    {
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        using var reg = ct.Register(() =>
        {
            if (_pending.TryRemove(id, out var t)) t.TrySetCanceled(ct);
            _ = SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "$/cancelRequest", ["params"] = new JsonObject { ["id"] = id } });
        });
        await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = ToNode(parameters) });
        return await tcs.Task;
    }

    public Task NotifyAsync(string method, object? parameters) =>
        SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = ToNode(parameters) });

    private static JsonNode? ToNode(object? value) => value switch
    {
        null => null,
        JsonNode n => n,
        _ => JsonSerializer.SerializeToNode(value, value.GetType(), Json)
    };

    private async Task SendAsync(JsonObject message)
    {
        if (_closed != 0) return;
        var body = Encoding.UTF8.GetBytes(message.ToJsonString(Json));
        var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        await _writeLock.WaitAsync();
        try
        {
            await _output.WriteAsync(header);
            await _output.WriteAsync(body);
            await _output.FlushAsync();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            Fail(ex.Message);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var length = await ReadHeaderAsync();
                if (length < 0) break;
                var body = new byte[length];
                await _input.ReadExactlyAsync(body, _cts.Token);
                Dispatch(body);
            }

            Fail(null);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or EndOfStreamException or InvalidOperationException)
        {
            Fail(ex is OperationCanceledException ? null : ex.Message);
        }
    }

    /// <summary>Reads header lines until the empty line; returns Content-Length or -1 at end of stream.</summary>
    private async Task<int> ReadHeaderAsync()
    {
        var length = -1;
        var line = new StringBuilder();
        var one = new byte[1];
        while (true)
        {
            var n = await _input.ReadAsync(one, _cts.Token);
            if (n == 0) return -1;
            var c = (char)one[0];
            if (c == '\n')
            {
                var text = line.ToString().TrimEnd('\r');
                line.Clear();
                if (text.Length == 0)
                {
                    if (length >= 0) return length;
                    continue;
                }

                if (text.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) && int.TryParse(text[15..].Trim(), out var l)) length = l;
            }
            else
            {
                line.Append(c);
            }
        }
    }

    private void Dispatch(byte[] body)
    {
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(body);
            root = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return;
        }

        var hasId = root.TryGetProperty("id", out var idElement) && idElement.ValueKind is JsonValueKind.Number or JsonValueKind.String;
        var hasMethod = root.TryGetProperty("method", out var methodElement);
        var parameters = root.TryGetProperty("params", out var p) ? p : default;

        if (hasMethod && hasId)
        {
            // Request from the server: answer it.
            object? result = null;
            try
            {
                result = RequestHandler?.Invoke(methodElement.GetString() ?? "", parameters);
            }
            catch (Exception)
            {
                // The handler must never break the connection.
            }

            var response = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = JsonNode.Parse(idElement.GetRawText()), ["result"] = ToNode(result) };
            _ = SendAsync(response);
            return;
        }

        if (hasMethod)
        {
            NotificationReceived?.Invoke(methodElement.GetString() ?? "", parameters);
            return;
        }

        if (hasId && idElement.ValueKind == JsonValueKind.Number && _pending.TryRemove(idElement.GetInt64(), out var tcs))
        {
            if (root.TryGetProperty("error", out var error))
                tcs.TrySetException(new LspException(error.TryGetProperty("message", out var m) ? m.GetString() ?? "error" : "error"));
            else
                tcs.TrySetResult(root.TryGetProperty("result", out var r) && r.ValueKind != JsonValueKind.Null ? r : null);
        }
    }

    private void Fail(string? reason)
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        foreach (var (_, tcs) in _pending) tcs.TrySetException(new LspException(reason ?? "connection closed"));
        _pending.Clear();
        Closed?.Invoke(reason);
    }

    public void Dispose()
    {
        _cts.Cancel();
        Fail(null);
        try
        {
            _input.Dispose();
            _output.Dispose();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
    }
}

public sealed class LspException(string message) : Exception(message);
