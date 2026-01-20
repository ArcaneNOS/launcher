using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using Launcher.Models;
using Launcher.Services.Interfaces;

namespace Launcher.Services;

/// <summary>
///     Service for managing game file downloads with progress tracking and integrity verification.
/// </summary>
public class DownloadService : IDownloadService
{
    private readonly ICloudStorageService _cloudStorage;
    private readonly ConcurrentQueue<FileEntry> _downloadQueue = new();
    private readonly ISettingsService _settingsService;

    private CancellationTokenSource? _cancellationTokenSource;
    private bool _isPaused;

    public DownloadService(ICloudStorageService cloudStorage, ISettingsService settingsService)
    {
        _cloudStorage = cloudStorage;
        _settingsService = settingsService;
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
            // Determine files that need to be downloaded
            var filesToDownload = await GetFilesToDownloadAsync(manifest, destinationPath);

            var totalSize = filesToDownload.Sum(f => f.Size);
            long downloadedSize = 0;

            foreach (var file in filesToDownload)
            {
                if (_cancellationTokenSource.Token.IsCancellationRequested)
                    break;

                // Wait while paused
                while (_isPaused) await Task.Delay(100, _cancellationTokenSource.Token);

                var localPath = Path.Combine(destinationPath, file.Path);

                var progress = new Progress<DownloadProgress>(p =>
                {
                    CurrentProgress = new DownloadProgress
                    {
                        FileName = file.Path,
                        BytesDownloaded = downloadedSize + p.BytesDownloaded,
                        TotalBytes = totalSize,
                        SpeedBytesPerSecond = p.SpeedBytesPerSecond,
                        EstimatedTimeRemaining = p.EstimatedTimeRemaining
                    };
                    ProgressChanged?.Invoke(this, CurrentProgress);
                });

                await _cloudStorage.DownloadFileAsync(
                    $"client/{file.Path}",
                    localPath,
                    progress,
                    _cancellationTokenSource.Token);

                // Verify file integrity
                var localHash = await ComputeFileHashAsync(localPath);
                if (!localHash.Equals(file.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Hash mismatch for {file.Path}");

                downloadedSize += file.Size;
            }

            DownloadCompleted?.Invoke(this, destinationPath);
        }
        catch (OperationCanceledException)
        {
            // Download cancelled by user
        }
        catch (Exception ex)
        {
            DownloadFailed?.Invoke(this, ex);
        }
        finally
        {
            IsDownloading = false;
            CurrentProgress = null;
        }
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

    /// <summary>
    ///     Compares local files with manifest and returns files that need to be downloaded.
    /// </summary>
    private async Task<List<FileEntry>> GetFilesToDownloadAsync(GameManifest manifest, string destinationPath)
    {
        var filesToDownload = new List<FileEntry>();

        foreach (var file in manifest.Files)
        {
            var localPath = Path.Combine(destinationPath, file.Path);

            if (!File.Exists(localPath))
            {
                filesToDownload.Add(file);
                continue;
            }

            // Check if local file is up to date
            var localHash = await ComputeFileHashAsync(localPath);
            if (!localHash.Equals(file.Hash, StringComparison.OrdinalIgnoreCase)) filesToDownload.Add(file);
        }

        return filesToDownload;
    }

    /// <summary>
    ///     Computes SHA256 hash of a file.
    /// </summary>
    private static async Task<string> ComputeFileHashAsync(string filePath)
    {
        using var sha256 = SHA256.Create();
        await using var stream = File.OpenRead(filePath);
        var hash = await sha256.ComputeHashAsync(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}