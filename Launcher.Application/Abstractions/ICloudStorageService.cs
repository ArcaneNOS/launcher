using Launcher.Domain.Downloads;
using Launcher.Domain.Manifests;

namespace Launcher.Application.Abstractions;

public interface ICloudStorageService
{
    Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default);

    /// <summary>
    ///     Downloads a remote file to <paramref name="localPath" /> and returns the SHA-256
    ///     (lowercase hex) of the resulting file content when the implementation computed it
    ///     while streaming, or null when it cannot vouch for the bytes on disk. A returned
    ///     hash lets callers verify integrity without re-reading the file.
    /// </summary>
    Task<string?> DownloadFileAsync(
        string remotePath,
        string localPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Downloads one byte range into <paramref name="localPath" /> and returns the SHA-256
    ///     (lowercase hex) of the streamed chunk when the implementation computed it while
    ///     downloading. A returned hash lets callers verify chunk integrity without re-reading
    ///     the chunk from disk.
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
