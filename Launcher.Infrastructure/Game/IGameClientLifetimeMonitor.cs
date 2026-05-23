namespace Launcher.Infrastructure.Game;

public interface IGameClientLifetimeMonitor
{
    string CreatePipeName(string? accountId);
    IGameClientLifetimeLease Watch(string pipeName, Action<string> onClosed);
}

public interface IGameClientLifetimeLease : IDisposable
{
    string PipeName { get; }
}
