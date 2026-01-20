using Launcher.Models;

namespace Launcher.Services.Interfaces;

public interface IDownloadService
{
    bool IsDownloading { get; }
    DownloadProgress? CurrentProgress { get; }
    event EventHandler<DownloadProgress>? ProgressChanged;
    event EventHandler<string>? DownloadCompleted;
    event EventHandler<Exception>? DownloadFailed;

    Task StartDownloadAsync(GameManifest manifest, string destinationPath,
        CancellationToken cancellationToken = default);

    Task PauseDownloadAsync();
    Task ResumeDownloadAsync();
    Task CancelDownloadAsync();
}