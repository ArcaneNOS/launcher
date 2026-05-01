namespace Launcher.Application.Abstractions;

public interface ILauncherUpdateService
{
    string? CurrentVersion { get; }
    string? LatestVersion { get; }
    bool IsUpdateAvailable { get; }
    event EventHandler<string>? UpdateAvailable;
    event EventHandler? UpdateDownloaded;

    Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default);
    Task DownloadUpdateAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default);
    void ApplyUpdateAndRestart();
}
