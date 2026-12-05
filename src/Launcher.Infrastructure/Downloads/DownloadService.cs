using System.Security.Cryptography;
using Launcher.Application.Abstractions;
using Launcher.Domain.Downloads;
using Launcher.Domain.Manifests;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Launcher.Infrastructure.Downloads;

/// <summary>
///     Service for managing game file downloads with progress tracking.
/// </summary>
public class DownloadService : IDownloadService
{
    private const int MinimumParallelDownloads = 8;
    private const int MaximumParallelDownloads = 32;

    private readonly ICloudStorageService _cloudStorage;
    private readonly ILogger<DownloadService> _logger;
    private readonly ISettingsRepository? _settingsRepository;

    private readonly object _downloadLock = new();
    private CancellationTokenSource? _cancellationTokenSource;
    private Task? _cancelCallbacks;
    private volatile TaskCompletionSource? _pauseGate;

    public DownloadService(
        ICloudStorageService cloudStorage,
        ILogger<DownloadService>? logger = null,
        ISettingsRepository? settingsRepository = null)
    {
        _cloudStorage = cloudStorage;
        _logger = logger ?? NullLogger<DownloadService>.Instance;
        _settingsRepository = settingsRepository;
    }

    public event EventHandler<DownloadProgress>? ProgressChanged;
    public event EventHandler<string>? DownloadCompleted;
    public event EventHandler<Exception>? DownloadFailed;

    public bool IsDownloading => Volatile.Read(ref _cancellationTokenSource) is not null;
    public DownloadProgress? CurrentProgress { get; private set; }

    public async Task StartDownloadAsync(
        GameManifest manifest,
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        CancellationTokenSource source;
        lock (_downloadLock)
        {
            if (_cancellationTokenSource is not null)
                return;
            _pauseGate = null;
            source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Volatile.Write(ref _cancellationTokenSource, source);
        }

        try
        {
            var downloadToken = source.Token;
            // Escape the caller's SynchronizationContext: launched from the UI thread, every
            // continuation of every parallel chunk stream would otherwise resume on the WPF
            // dispatcher, serializing all download I/O through the UI thread.
            await Task.Run(() => RunDownloadAsync(manifest, destinationPath, downloadToken), CancellationToken.None);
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
            Task? callbacks;
            lock (_downloadLock)
            {
                CurrentProgress = null;
                callbacks = _cancelCallbacks;
                _cancelCallbacks = null;
                Volatile.Write(ref _cancellationTokenSource, null);
            }
            try
            {
                if (callbacks is not null)
                    await callbacks.ConfigureAwait(false);
            }
            finally
            {
                source.Dispose();
            }
        }
    }

    private async Task RunDownloadAsync(
        GameManifest manifest,
        string destinationPath,
        CancellationToken downloadToken)
    {
        GameInstallFiles.ValidateManifest(manifest);
        ReportProgress(new DownloadProgress
        {
            FileName = "Checking files",
            TotalBytes = manifest.TotalSize > 0 ? manifest.TotalSize : manifest.Files.Sum(file => file.Size)
        });

        CleanupStaleChunkTempFiles(destinationPath);
        var operations = await DownloadPlanner.PlanAsync(manifest, destinationPath, downloadToken);

        var parallelDownloads = await ResolveParallelDownloadsAsync(downloadToken);
        using var operationLimiter = new SemaphoreSlim(parallelDownloads);
        using var downloadLimiter = new SemaphoreSlim(parallelDownloads);
        var progress = new DownloadProgressAggregator(operations, ReportProgress);
        _logger.LogInformation(
            "Starting download: {OperationCount} operations, {TotalBytes} bytes, {Parallelism} parallel transfers",
            operations.Count,
            operations.Sum(operation => operation.BytesToDownload),
            parallelDownloads);

        var downloadTasks = operations
            .Select((operation, index) => ProcessOperationWithLimiterAsync(
                operation,
                index,
                destinationPath,
                progress,
                operationLimiter,
                downloadLimiter,
                downloadToken))
            .ToArray();
        await Task.WhenAll(downloadTasks);
        downloadToken.ThrowIfCancellationRequested();
        _logger.LogInformation("All download operations finished");
        progress.ReportFinalizing();
    }

    private void CleanupStaleChunkTempFiles(string destinationPath)
    {
        if (!Directory.Exists(destinationPath))
            return;

        var deletedCount = 0;
        long deletedBytes = 0;
        foreach (var tempPath in Directory.EnumerateFiles(
                     destinationPath,
                     "*.chunks-*.tmp",
                     new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            try
            {
                deletedBytes += new FileInfo(tempPath).Length;
                File.Delete(tempPath);
                deletedCount++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Could not delete stale chunk temp file {Path}", tempPath);
            }
        }

        if (deletedCount > 0)
        {
            _logger.LogInformation(
                "Deleted {Count} stale chunk temp files ({Bytes} bytes) before download planning",
                deletedCount,
                deletedBytes);
        }
    }

    private void ReportProgress(DownloadProgress progress)
    {
        CurrentProgress = progress;
        ProgressChanged?.Invoke(this, progress);
    }

    public Task PauseDownloadAsync()
    {
        if (_pauseGate is null)
        {
            Interlocked.CompareExchange(
                ref _pauseGate,
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
                null);
        }

        return Task.CompletedTask;
    }

    public Task ResumeDownloadAsync()
    {
        Interlocked.Exchange(ref _pauseGate, null)?.TrySetResult();
        return Task.CompletedTask;
    }

    public Task CancelDownloadAsync()
    {
        lock (_downloadLock)
        {
            if (_cancellationTokenSource is null)
                return Task.CompletedTask;
            return _cancelCallbacks ??= _cancellationTokenSource.CancelAsync();
        }
    }

    private async Task ProcessOperationAsync(
        DownloadOperation operation,
        int operationIndex,
        string destinationPath,
        DownloadProgressAggregator progress,
        SemaphoreSlim downloadLimiter,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await WaitWhilePausedAsync(cancellationToken);

        var file = operation.RemoteFile;
        var localPath = GameInstallFiles.Resolve(destinationPath, file.Path);

        if (operation.Mode == DownloadMode.Patch &&
            operation.LocalFile is not null &&
            await TryPatchFileAsync(
                file,
                operation.LocalFile,
                localPath,
                operation.ChangedChunks,
                new Progress<long>(bytesDownloaded =>
                    progress.Report(operationIndex, file.Path, bytesDownloaded)),
                downloadLimiter,
                cancellationToken))
        {
            progress.Complete(operationIndex, file.Path);
            return;
        }

        if (operation.Mode == DownloadMode.Patch)
        {
            progress.SetOperationTotal(operationIndex, file.Size);
        }

        await DownloadFullFileAsync(
            file,
            localPath,
            operationIndex,
            progress,
            downloadLimiter,
            cancellationToken);
        progress.Complete(operationIndex, file.Path);
    }

    private async Task WaitWhilePausedAsync(CancellationToken cancellationToken)
    {
        while (_pauseGate is { } gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await gate.Task.WaitAsync(cancellationToken);
        }
    }

    private async Task ProcessOperationWithLimiterAsync(
        DownloadOperation operation,
        int operationIndex,
        string destinationPath,
        DownloadProgressAggregator progress,
        SemaphoreSlim operationLimiter,
        SemaphoreSlim downloadLimiter,
        CancellationToken cancellationToken)
    {
        await operationLimiter.WaitAsync(cancellationToken);
        try
        {
            await ProcessOperationAsync(
                operation,
                operationIndex,
                destinationPath,
                progress,
                downloadLimiter,
                cancellationToken);
        }
        finally
        {
            operationLimiter.Release();
        }
    }

    private async Task DownloadFullFileAsync(
        FileEntry file,
        string localPath,
        int operationIndex,
        DownloadProgressAggregator progressAggregator,
        SemaphoreSlim downloadLimiter,
        CancellationToken cancellationToken)
    {
        var partialPath = BuildPartialDownloadPath(file, localPath);
        GameInstallFiles.RejectLink(partialPath);
        DeleteStalePartialDownloads(localPath, partialPath);
        if (GameInstallFiles.TryGetLength(partialPath, out var completedPartialLength) &&
            completedPartialLength == file.Size)
        {
            if (await DownloadedFileMatchesRequiredHashAsync(file, partialPath, cancellationToken))
            {
                File.Move(partialPath, localPath, true);
                return;
            }

            TryDelete(partialPath);
        }

        var progress = new InlineProgress<DownloadProgress>(p =>
        {
            progressAggregator.Report(operationIndex, file.Path, p.BytesDownloaded);
        });

        // A full file is one resumable HTTP stream. The legacy implementation expanded every
        // file into 1 MiB ranges, turning a full install into thousands of requests. Ranges are
        // retained only for delta-patching a file described by a trusted local manifest.
        await DownloadFullFileStreamAsync(file, partialPath, progress, downloadLimiter, cancellationToken);

        if (!GameInstallFiles.TryGetLength(partialPath, out var downloadedLength) ||
            downloadedLength != file.Size)
        {
            _logger.LogWarning(
                "Full CDN response for {Path} had the wrong size; expected {ExpectedSize}, got {ActualSize}. " +
                "Discarding it and retrying once as the exact byte range 0-{LastByte}.",
                file.Path,
                file.Size,
                downloadedLength,
                Math.Max(0, file.Size - 1));
            TryDelete(partialPath);

            if (file.Size > 0)
            {
                await DownloadExactFileRangeAsync(
                    file,
                    partialPath,
                    operationIndex,
                    progressAggregator,
                    downloadLimiter,
                    cancellationToken);
            }
            else
            {
                await File.WriteAllBytesAsync(partialPath, [], cancellationToken);
            }
        }

        VerifyDownloadedFileSize(file, partialPath);
        progressAggregator.ReportVerifying(operationIndex, file.Path);
        if (!await DownloadedFileMatchesRequiredHashAsync(file, partialPath, cancellationToken))
        {
            TryDelete(partialPath);
            throw new InvalidDataException($"Downloaded file hash mismatch for {file.Path}.");
        }

        File.Move(partialPath, localPath, true);
    }

    private async Task<string?> DownloadFullFileStreamAsync(
        FileEntry file,
        string localPath,
        IProgress<DownloadProgress>? progress,
        SemaphoreSlim downloadLimiter,
        CancellationToken cancellationToken)
    {
        await WaitWhilePausedAsync(cancellationToken);
        await downloadLimiter.WaitAsync(cancellationToken);
        try
        {
            return await _cloudStorage.DownloadFileAsync(
                BuildRemotePath(file),
                localPath,
                progress,
                cancellationToken);
        }
        finally
        {
            downloadLimiter.Release();
        }
    }

    private async Task DownloadExactFileRangeAsync(
        FileEntry file,
        string localPath,
        int operationIndex,
        DownloadProgressAggregator progressAggregator,
        SemaphoreSlim downloadLimiter,
        CancellationToken cancellationToken)
    {
        await WaitWhilePausedAsync(cancellationToken);
        await downloadLimiter.WaitAsync(cancellationToken);
        try
        {
            await _cloudStorage.DownloadChunkAsync(
                BuildRemotePath(file),
                localPath,
                0,
                file.Size,
                cancellationToken,
                new InlineProgress<long>(bytesDownloaded =>
                    progressAggregator.Report(operationIndex, file.Path, bytesDownloaded)));
        }
        finally
        {
            downloadLimiter.Release();
        }
    }

    private static void VerifyDownloadedFileSize(FileEntry file, string localPath)
    {
        if (!GameInstallFiles.TryGetLength(localPath, out var localLength) ||
            localLength != file.Size)
        {
            TryDelete(localPath);
            throw new InvalidDataException(
                $"Downloaded file size mismatch for {file.Path}: expected {file.Size}, got {localLength}");
        }
    }

    /// <summary>
    ///     Downloads one exact byte range. HTTPS authenticates the CDN response and the storage
    ///     layer rejects short or non-206 responses. The explicit Repair action remains the
    ///     exhaustive SHA-256 path for users who need a full integrity check.
    /// </summary>
    private async Task DownloadChunkAsync(
        string remotePath,
        string localPath,
        ChunkInfo chunk,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        await _cloudStorage.DownloadChunkAsync(
            remotePath,
            localPath,
            chunk.Offset,
            chunk.Size,
            cancellationToken,
            progress);
    }

    private static Task<bool> DownloadedFileMatchesRequiredHashAsync(
        FileEntry file,
        string localPath,
        CancellationToken cancellationToken)
    {
        return GameInstallFiles.RequiresContentValidation(file.Path)
            ? GameInstallFiles.MatchesHashAsync(localPath, file.Hash, cancellationToken)
            : Task.FromResult(true);
    }

    /// <summary>
    ///     Appends the manifest content hash as a version query param. The CDN worker forwards
    ///     it into the B2 subrequest URL so each content revision gets its own edge-cache entry
    ///     (and signals that the object is immutable and safe to cache aggressively); without
    ///     it, long-TTL edge caching would keep serving old bytes after an update republishes
    ///     the same path.
    /// </summary>
    private static string BuildRemotePath(FileEntry file)
    {
        var escaped = string.Join("/", file.Path.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));
        var path = $"client/{escaped}";
        return GameInstallFiles.IsSha256(file.Hash) ? $"{path}?v={file.Hash.ToLowerInvariant()}" : path;
    }

    private static string BuildPartialDownloadPath(FileEntry file, string localPath)
    {
        var revision = GameInstallFiles.IsSha256(file.Hash)
            ? file.Hash[..16].ToLowerInvariant()
            : file.Size.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return $"{localPath}.arcane-{revision}.part";
    }

    private static void DeleteStalePartialDownloads(string localPath, string currentPartialPath)
    {
        var directory = Path.GetDirectoryName(localPath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;

        var pattern = $"{Path.GetFileName(localPath)}.arcane-*.part";
        foreach (var path in Directory.EnumerateFiles(directory, pattern, SearchOption.TopDirectoryOnly))
        {
            if (!path.Equals(currentPartialPath, StringComparison.OrdinalIgnoreCase))
                TryDelete(path);
        }
    }

    private async Task<int> ResolveParallelDownloadsAsync(CancellationToken cancellationToken)
    {
        if (_settingsRepository is not null)
        {
            try
            {
                var settings = await _settingsRepository.LoadAsync(cancellationToken);
                if (settings.ParallelDownloads > 0)
                    return Math.Clamp(settings.ParallelDownloads, 1, MaximumParallelDownloads);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not load launcher download settings; using automatic parallelism");
            }
        }

        return ResolveAutomaticParallelDownloads();
    }

    private static int ResolveAutomaticParallelDownloads()
    {
        return Math.Clamp(Environment.ProcessorCount * 2, MinimumParallelDownloads, MaximumParallelDownloads);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private async Task<bool> TryPatchFileAsync(
        FileEntry remoteFile,
        FileEntry localFile,
        string localPath,
        IReadOnlyList<ChunkInfo> changedChunks,
        IProgress<long>? progress,
        SemaphoreSlim downloadLimiter,
        CancellationToken cancellationToken)
    {
        try
        {
            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            if (!File.Exists(localPath))
                return false;

            var localLength = new FileInfo(localPath).Length;
            if (localLength != localFile.Size)
                return false;

            if (remoteFile.Size != localLength)
            {
                await using var resizeStream = new FileStream(
                    localPath,
                    FileMode.Open,
                    FileAccess.Write,
                    FileShare.ReadWrite);
                resizeStream.SetLength(remoteFile.Size);
            }

            var orderedChunks = changedChunks.OrderBy(chunk => chunk.Offset).ToArray();
            long patchTotalDownloaded = 0;
            var chunkProgressBytes = new long[orderedChunks.Length];
            var chunkProgressSync = new object();

            void ReportPatchProgress(int chunkProgressIndex, long bytesDownloaded)
            {
                long currentDownloaded;
                lock (chunkProgressSync)
                {
                    var previous = chunkProgressBytes[chunkProgressIndex];
                    if (bytesDownloaded <= previous)
                        return;

                    chunkProgressBytes[chunkProgressIndex] = bytesDownloaded;
                    patchTotalDownloaded += bytesDownloaded - previous;
                    currentDownloaded = patchTotalDownloaded;
                }

                progress?.Report(currentDownloaded);
            }

            async Task DownloadChangedChunkAsync(ChunkInfo chunk, int chunkProgressIndex)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await WaitWhilePausedAsync(cancellationToken);
                await downloadLimiter.WaitAsync(cancellationToken);
                try
                {
                    await DownloadChunkAsync(
                        BuildRemotePath(remoteFile),
                        localPath,
                        chunk,
                        new InlineProgress<long>(bytesDownloaded =>
                            ReportPatchProgress(chunkProgressIndex, bytesDownloaded)),
                        cancellationToken);
                }
                finally
                {
                    downloadLimiter.Release();
                }

                ReportPatchProgress(chunkProgressIndex, chunk.Size);
            }

            var tasks = orderedChunks
                .Select(DownloadChangedChunkAsync)
                .ToArray();
            await Task.WhenAll(tasks);

            var patchedLength = new FileInfo(localPath).Length;
            if (patchedLength != remoteFile.Size)
                throw new InvalidDataException(
                    $"Patched file size mismatch for {remoteFile.Path}: expected {remoteFile.Size}, got {patchedLength}");

            if (!await DownloadedFileMatchesRequiredHashAsync(remoteFile, localPath, cancellationToken))
                throw new InvalidDataException($"Patched file hash mismatch for {remoteFile.Path}.");

            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Chunk patch failed for {Path}; falling back to full download", remoteFile.Path);
            return false;
        }
    }

    private sealed class InlineProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;

        public InlineProgress(Action<T> handler)
        {
            _handler = handler;
        }

        public void Report(T value)
        {
            _handler(value);
        }
    }
}
