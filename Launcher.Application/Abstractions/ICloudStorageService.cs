using Launcher.Domain.Downloads;
using Launcher.Domain.Manifests;

namespace Launcher.Application.Abstractions;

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
        CancellationToken cancellationToken = default,
        IProgress<long>? progress = null);

    Task<bool> FileExistsAsync(string remotePath, CancellationToken cancellationToken = default);

    Task<string> GetFileHashAsync(string remotePath, CancellationToken cancellationToken = default);
}
