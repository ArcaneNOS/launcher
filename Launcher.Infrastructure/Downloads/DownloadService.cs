using System.Security.Cryptography;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Domain.Downloads;
using Launcher.Domain.Manifests;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Launcher.Infrastructure.Downloads;

/// <summary>
///     Service for managing game file downloads with progress tracking and integrity verification.
/// </summary>
public class DownloadService : IDownloadService
{
    private readonly ICloudStorageService _cloudStorage;
    private readonly ILogger<DownloadService> _logger;

    private CancellationTokenSource? _cancellationTokenSource;
    private bool _isPaused;

    public DownloadService(
        ICloudStorageService cloudStorage,
        ILogger<DownloadService>? logger = null)
    {
        _cloudStorage = cloudStorage;
        _logger = logger ?? NullLogger<DownloadService>.Instance;
    }

    public event EventHandler<DownloadProgress>? ProgressChanged;
    public event EventHandler<string>? DownloadCompleted;
    public event EventHandler<Exception>? DownloadFailed;

    public bool IsDownloading { get; private set; }
    public DownloadProgress? CurrentProgress { get; private set; }

    public async Task StartDownloadAsync(
        GameManifest manifest,
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        if (IsDownloading)
            return;

        IsDownloading = true;
        _isPaused = false;
        _cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        try
        {
            var downloadToken = _cancellationTokenSource.Token;
            ReportProgress(new DownloadProgress
            {
                FileName = "Checking files",
                TotalBytes = manifest.TotalSize > 0 ? manifest.TotalSize : manifest.Files.Sum(file => file.Size)
            });

            var filesToDownload = await GetFilesToDownloadAsync(manifest, destinationPath, downloadToken);

            var totalSize = filesToDownload.Sum(f => f.Size);
            long downloadedSize = 0;

            foreach (var file in filesToDownload)
            {
                downloadToken.ThrowIfCancellationRequested();

                while (_isPaused)
                {
                    downloadToken.ThrowIfCancellationRequested();
                    await Task.Delay(100, downloadToken);
                }

                var localPath = Path.Combine(destinationPath, file.Path);

                var progress = new Progress<DownloadProgress>(p =>
                {
                    ReportProgress(new DownloadProgress
                    {
                        FileName = file.Path,
                        BytesDownloaded = downloadedSize + p.BytesDownloaded,
                        TotalBytes = totalSize,
                        SpeedBytesPerSecond = p.SpeedBytesPerSecond,
                        EstimatedTimeRemaining = p.EstimatedTimeRemaining
                    });
                });

                await _cloudStorage.DownloadFileAsync(
                    BuildVersionedRemotePath(file),
                    localPath,
                    progress,
                    downloadToken);

                var localHash = await ComputeFileHashAsync(localPath, downloadToken);
                if (!localHash.Equals(file.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Hash mismatch for {file.Path}");

                downloadedSize += file.Size;
            }

            downloadToken.ThrowIfCancellationRequested();
            DownloadCompleted?.Invoke(this, destinationPath);
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogInformation(ex, "Game download was cancelled");
            DownloadFailed?.Invoke(this, ex);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Game download failed");
            DownloadFailed?.Invoke(this, ex);
        }
        finally
        {
            IsDownloading = false;
            CurrentProgress = null;
        }
    }

    private void ReportProgress(DownloadProgress progress)
    {
        CurrentProgress = progress;
        ProgressChanged?.Invoke(this, progress);
    }

    public Task PauseDownloadAsync()
    {
        _isPaused = true;
        return Task.CompletedTask;
    }

    public Task ResumeDownloadAsync()
    {
        _isPaused = false;
        return Task.CompletedTask;
    }

    public Task CancelDownloadAsync()
    {
        _cancellationTokenSource?.Cancel();
        IsDownloading = false;
        return Task.CompletedTask;
    }

    private static async Task<IReadOnlyList<FileEntry>> GetFilesToDownloadAsync(
        GameManifest manifest,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        var localManifest = await LoadLocalManifestAsync(destinationPath, cancellationToken);
        var localFiles = localManifest?.Files.ToDictionary(
            file => file.Path,
            StringComparer.OrdinalIgnoreCase);

        var filesToDownload = new List<FileEntry>();
        foreach (var file in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (NeedsDownload(destinationPath, file, localFiles))
                filesToDownload.Add(file);
        }

        return filesToDownload;
    }

    private static bool NeedsDownload(
        string destinationPath,
        FileEntry remoteFile,
        IReadOnlyDictionary<string, FileEntry>? localFiles)
    {
        var localPath = Path.Combine(destinationPath, remoteFile.Path);
        if (!File.Exists(localPath))
            return true;

        long localLength;
        try
        {
            localLength = new FileInfo(localPath).Length;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }

        if (localLength != remoteFile.Size)
            return true;

        if (localFiles is null ||
            !localFiles.TryGetValue(remoteFile.Path, out var localFile))
        {
            return true;
        }

        return localFile.Size != remoteFile.Size ||
               !localFile.Hash.Equals(remoteFile.Hash, StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildVersionedRemotePath(FileEntry file)
    {
        var normalizedPath = file.Path.Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrWhiteSpace(file.Hash))
            return $"client/{normalizedPath}";

        return $"client/{normalizedPath}?v={Uri.EscapeDataString(file.Hash)}";
    }

    private static async Task<GameManifest?> LoadLocalManifestAsync(
        string destinationPath,
        CancellationToken cancellationToken)
    {
        var manifestPath = Path.Combine(destinationPath, "manifest.json");
        if (!File.Exists(manifestPath))
            return null;

        try
        {
            await using var stream = File.OpenRead(manifestPath);
            return await JsonSerializer.DeserializeAsync<GameManifest>(
                stream,
                cancellationToken: cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static async Task<string> ComputeFileHashAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        using var sha256 = SHA256.Create();
        await using var stream = File.OpenRead(filePath);
        var hash = await sha256.ComputeHashAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
