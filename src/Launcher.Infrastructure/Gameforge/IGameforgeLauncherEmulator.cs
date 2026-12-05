using System.Diagnostics;

namespace Launcher.Infrastructure.Gameforge;

/// <summary>
///     Interface for emulating the Gameforge launcher to allow NoS0577 authentication.
/// </summary>
public interface IGameforgeLauncherEmulator : IDisposable
{
    /// <summary>
    ///     Gets the session ID for this emulator instance.
    /// </summary>
    string SessionId { get; }

    /// <summary>
    ///     Gets a value indicating whether the pipe server is ready.
    /// </summary>
    bool IsReady { get; }

    /// <summary>
    ///     Raised when a client connects to the named pipe.
    /// </summary>
    event EventHandler<ClientConnectedEventArgs>? ClientConnected;

    /// <summary>
    ///     Raised when a JSON-RPC request is received.
    /// </summary>
    event EventHandler<JsonRpcRequestEventArgs>? RequestReceived;

    /// <summary>
    ///     Raised when the emulator encounters an error.
    /// </summary>
    event EventHandler<EmulatorErrorEventArgs>? ErrorOccurred;

    /// <summary>
    ///     Launches the game client with Gameforge authentication.
    /// </summary>
    Task<Process?> LaunchAsync(CancellationToken cancellationToken = default);
}

public class ClientConnectedEventArgs : EventArgs
{
    public DateTime ConnectedAt { get; init; } = DateTime.Now;
}

public class JsonRpcRequestEventArgs : EventArgs
{
    public required string Method { get; init; }
    public object? Result { get; init; }
    public DateTime ReceivedAt { get; init; } = DateTime.Now;
}

public class EmulatorErrorEventArgs : EventArgs
{
    public required string Message { get; init; }
    public Exception? Exception { get; init; }
    public DateTime OccurredAt { get; init; } = DateTime.Now;
}
