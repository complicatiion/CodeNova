namespace CodeNova.Platform.Terminal;

/// <summary>A program behind the terminal view (local shell over ConPTY).</summary>
public interface ITerminalConnection : IDisposable
{
    /// <summary>Data from the program; raised on a background thread.</summary>
    event Action<byte[]>? DataReceived;

    /// <summary>Connection ended; null = normal close, otherwise the reason.</summary>
    event Action<string?>? Closed;

    bool IsConnected { get; }

    Task ConnectAsync(int columns, int rows, CancellationToken ct);
    void Send(byte[] data);
    void Resize(int columns, int rows);
}
