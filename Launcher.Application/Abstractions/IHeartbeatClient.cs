namespace Launcher.Application.Abstractions;

public interface IHeartbeatClient
{
    bool IsRunning { get; }

    event EventHandler<string>? SessionInvalidated;

    void Start(string token);

    void Stop();
}
