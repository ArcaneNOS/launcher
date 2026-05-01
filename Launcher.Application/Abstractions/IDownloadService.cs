using Launcher.Domain.Downloads;
using Launcher.Domain.Manifests;

namespace Launcher.Application.Abstractions;

public interface IDownloadService
{
    bool IsDownloading { get; }
    DownloadProgress? CurrentProgress { get; }
    event EventHandler<DownloadProgress>? ProgressChanged;
    event EventHandler<string>? DownloadCompleted;
    event EventHandler<Exception>? DownloadFailed;

    Task StartDownloadAsync(
        GameManifest manifest,
        string destinationPath,
        CancellationToken cancellationToken = default);

    Task PauseDownloadAsync();
    Task ResumeDownloadAsync();
    Task CancelDownloadAsync();
}
