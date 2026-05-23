namespace Launcher.Application.Abstractions;

public interface IHeartbeatClient
{
    bool IsRunning { get; }

    event EventHandler<string>? SessionInvalidated;

    Task<bool> PulseAsync(string token, CancellationToken cancellationToken = default);

    void Start(string token);

    void Stop();
}
