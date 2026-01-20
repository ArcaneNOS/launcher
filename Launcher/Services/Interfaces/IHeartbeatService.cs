namespace Launcher.Services.Interfaces;

public interface IHeartbeatService : IDisposable
{
    /// <summary>
    /// Starts sending heartbeats to the server.
    /// Call this after successful login.
    /// </summary>
    void Start(string token);

    /// <summary>
    /// Stops sending heartbeats.
    /// Call this on logout or app close.
    /// </summary>
    void Stop();

    /// <summary>
    /// Whether heartbeat is currently active.
    /// </summary>
    bool IsRunning { get; }

    /// <summary>
    /// Fired when server rejects the session (e.g., kicked due to duplicate login).
    /// </summary>
    event EventHandler<string>? SessionInvalidated;
}
