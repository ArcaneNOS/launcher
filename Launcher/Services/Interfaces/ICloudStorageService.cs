using Launcher.Models;

namespace Launcher.Services.Interfaces;

public interface ICloudStorageService
{
    Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default);

    Task DownloadFileAsync(
        string remotePath,
        string localPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task DownloadChunkAsync(
        string remotePath,
        string localPath,
        long offset,
        long length,
        CancellationToken cancellationToken = default);

    Task<bool> FileExistsAsync(string remotePath, CancellationToken cancellationToken = default);

    Task<string> GetFileHashAsync(string remotePath, CancellationToken cancellationToken = default);
}