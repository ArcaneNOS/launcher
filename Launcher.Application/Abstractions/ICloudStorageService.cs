using Launcher.Domain.Downloads;
using Launcher.Domain.Manifests;

namespace Launcher.Application.Abstractions;

public interface ICloudStorageService
{
    Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default);

    /// <summary>
    ///     Downloads a remote file to <paramref name="localPath" />. The optional return value
    ///     is retained for third-party storage adapters that already expose a digest; the Arcane
    ///     CDN adapter returns null so the normal update path never hashes payload bytes.
    /// </summary>
    Task<string?> DownloadFileAsync(
        string remotePath,
        string localPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Downloads one exact byte range into <paramref name="localPath" />. The optional digest
    ///     return is kept for adapter compatibility and is not required by the fast update path.
    /// </summary>
    Task<string?> DownloadChunkAsync(
        string remotePath,
        string localPath,
        long offset,
        long length,
        CancellationToken cancellationToken = default,
        IProgress<long>? progress = null);

    Task<bool> FileExistsAsync(string remotePath, CancellationToken cancellationToken = default);

    Task<string> GetFileHashAsync(string remotePath, CancellationToken cancellationToken = default);
}
