using Launcher.Domain.Downloads;
using Launcher.Domain.Game;

namespace Launcher.Application.Abstractions;

public interface IGameService
{
    GameInfo GameInfo { get; }
    int RunningInstanceCount { get; }
    int MaxRunningInstances { get; }
    bool IsAccountRunning(string? accountId);
    event EventHandler<GameState>? GameStateChanged;

    Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default);
    Task InstallGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default);
    Task UpdateGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default);
    Task<bool> VerifyIntegrityAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default);
    Task RepairGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default);
    Task LaunchGameAsync(
        string? token = null,
        string? accountName = null,
        string? accountId = null,
        long? accountNumericId = null);
    Task UninstallGameAsync();
}
