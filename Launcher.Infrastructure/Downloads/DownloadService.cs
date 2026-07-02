using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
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
    private const string ClientConfigFileName = "Config.dat";
    private const int MinimumParallelDownloads = 8;
    private const int MaximumParallelDownloads = 32;

    private readonly ICloudStorageService _cloudStorage;
    private readonly ILogger<DownloadService> _logger;
    private readonly ISettingsRepository? _settingsRepository;

    private volatile CancellationTokenSource? _cancellationTokenSource;
    private volatile TaskCompletionSource? _pauseGate;
    private int _isDownloadingFlag;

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

    public bool IsDownloading => Volatile.Read(ref _isDownloadingFlag) == 1;
    public DownloadProgress? CurrentProgress { get; private set; }

    public async Task StartDownloadAsync(
        GameManifest manifest,
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _isDownloadingFlag, 1) == 1)
            return;

        _pauseGate = null;
        _cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        try
        {
            var downloadToken = _cancellationTokenSource.Token;
            // Escape the caller's SynchronizationContext: launched from the UI thread, every
            // continuation of every parallel chunk stream would otherwise resume on the WPF
            // dispatcher, serializing all download I/O through the UI thread.
            await Task.Run(() => RunDownloadAsync(manifest, destinationPath, downloadToken), CancellationToken.None);
            DownloadCompleted?.Invoke(this, destinationPath);
        }
        catch (OperationCanceledException ex)
        {
            _cancellationTokenSource.Cancel();
            _logger.LogInformation(ex, "Game download was cancelled");
            DownloadFailed?.Invoke(this, ex);
        }
        catch (Exception ex)
        {
            _cancellationTokenSource.Cancel();
            _logger.LogError(ex, "Game download failed");
            DownloadFailed?.Invoke(this, ex);
        }
        finally
        {
            Volatile.Write(ref _isDownloadingFlag, 0);
            CurrentProgress = null;
        }
    }

    private async Task RunDownloadAsync(
        GameManifest manifest,
        string destinationPath,
        CancellationToken downloadToken)
    {
        ReportProgress(new DownloadProgress
        {
            FileName = "Checking files",
            TotalBytes = manifest.TotalSize > 0 ? manifest.TotalSize : manifest.Files.Sum(file => file.Size)
        });

        CleanupStaleChunkTempFiles(destinationPath);
        var operations = await GetDownloadOperationsAsync(manifest, destinationPath, downloadToken);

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
                     SearchOption.AllDirectories))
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
        _cancellationTokenSource?.Cancel();
        Volatile.Write(ref _isDownloadingFlag, 0);
        return Task.CompletedTask;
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
        var localPath = Path.Combine(destinationPath, file.Path);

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
        var progress = new Progress<DownloadProgress>(p =>
        {
            progressAggregator.Report(operationIndex, file.Path, p.BytesDownloaded);
        });

        var verifiedByChunkHashes = false;
        string? streamedContentHash = null;
        if (HasUsableChunks(file))
        {
            try
            {
                await DownloadChunkedFullFileAsync(
                    file,
                    localPath,
                    operationIndex,
                    progressAggregator,
                    downloadLimiter,
                    cancellationToken);
                // Each chunk was hash-verified as it arrived (from the OS page cache, so no
                // extra disk reads); a whole-file re-read would only repeat that work.
                verifiedByChunkHashes = file.Chunks.All(chunk => IsTrustworthyHash(chunk.Hash));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Parallel chunk download failed for {Path}; falling back to full file download", file.Path);
                streamedContentHash = await DownloadFullFileStreamAsync(file, localPath, progress, downloadLimiter, cancellationToken);
            }
        }
        else
        {
            streamedContentHash = await DownloadFullFileStreamAsync(file, localPath, progress, downloadLimiter, cancellationToken);
        }

        VerifyDownloadedFileSize(file, localPath);
        if (!verifiedByChunkHashes)
        {
            await VerifyDownloadedFileHashAsync(
                file,
                localPath,
                streamedContentHash,
                cancellationToken,
                _ => progressAggregator.ReportVerifying(operationIndex, file.Path));
        }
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

    private static void VerifyDownloadedFileSize(FileEntry file, string localPath)
    {
        var localLength = new FileInfo(localPath).Length;
        if (localLength != file.Size)
            throw new InvalidDataException(
                $"Downloaded file size mismatch for {file.Path}: expected {file.Size}, got {localLength}");
    }

    /// <summary>
    ///     Verifies that the freshly downloaded bytes hash to the value recorded in the manifest.
    ///     Size alone is not enough: an interrupted download leaves a correctly-sized file full of
    ///     zero-filled holes, which the game client then reads as a corrupt archive (EOutOfMemory).
    ///     A corrupt file is deleted so it is re-downloaded on the next attempt instead of persisting.
    /// </summary>
    private async Task VerifyDownloadedFileHashAsync(
        FileEntry file,
        string localPath,
        string? streamedContentHash,
        CancellationToken cancellationToken,
        Action<long>? onBytesHashed = null)
    {
        if (!IsTrustworthyHash(file.Hash))
            return;

        // The storage layer hashed the bytes while they streamed in; comparing that digest
        // replaces the whole-file disk re-read. The re-read remains only as a fallback for
        // sources that cannot vouch for what landed on disk.
        var actualHash = streamedContentHash ??
                         await ComputeFileSha256Async(localPath, cancellationToken, onBytesHashed);
        if (actualHash.Equals(file.Hash, StringComparison.OrdinalIgnoreCase))
            return;

        _logger.LogWarning(
            "Downloaded file {Path} is corrupt (hash {Actual} != expected {Expected}); deleting so it is re-fetched",
            file.Path,
            actualHash,
            file.Hash);
        TryDelete(localPath);
        throw new InvalidDataException(
            $"Downloaded file hash mismatch for {file.Path}: expected {file.Hash}, got {actualHash} " +
            "(file was corrupt, most likely from an interrupted download)");
    }

    private const int ChunkVerifyAttempts = 3;

    /// <summary>
    ///     Downloads one chunk and verifies its SHA-256 against the manifest before accepting it.
    ///     The chunk was just written, so the read-back is served from the OS page cache — no
    ///     physical disk read even on HDDs. A corrupt chunk is re-downloaded alone instead of
    ///     failing (or re-reading) the whole file.
    /// </summary>
    private async Task DownloadChunkWithVerificationAsync(
        string remotePath,
        string localPath,
        ChunkInfo chunk,
        string displayPath,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        var verifiable = IsTrustworthyHash(chunk.Hash);
        for (var attempt = 1; ; attempt++)
        {
            var streamedChunkHash = await _cloudStorage.DownloadChunkAsync(
                remotePath,
                localPath,
                chunk.Offset,
                chunk.Size,
                cancellationToken,
                progress);

            if (!verifiable ||
                ChunkHashMatches(streamedChunkHash, chunk.Hash) ||
                streamedChunkHash is null && await ChunkMatchesHashAsync(localPath, chunk, cancellationToken))
                return;

            if (attempt >= ChunkVerifyAttempts)
                throw new InvalidDataException(
                    $"Chunk {chunk.Index} of {displayPath} failed hash verification after {ChunkVerifyAttempts} attempts " +
                    "(bytes on disk do not match the manifest)");

            _logger.LogWarning(
                "Chunk {Index} of {Path} failed hash verification; re-downloading ({Attempt}/{MaxAttempts})",
                chunk.Index,
                displayPath,
                attempt,
                ChunkVerifyAttempts);
        }
    }

    private static bool ChunkHashMatches(string? actualHash, string expectedHash)
    {
        return actualHash is not null &&
               actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<bool> ChunkMatchesHashAsync(
        string path,
        ChunkInfo chunk,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: 128 * 1024,
            useAsync: true);
        if (stream.Length < chunk.Offset + chunk.Size)
            return false;

        stream.Seek(chunk.Offset, SeekOrigin.Begin);
        var actual = await ComputeSha256Async(stream, chunk.Size, cancellationToken);
        return actual.Equals(chunk.Hash, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTrustworthyHash(string? hash)
    {
        return !string.IsNullOrEmpty(hash) &&
               hash.Length == 64 &&
               hash.All(Uri.IsHexDigit);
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
        var path = $"client/{file.Path}";
        return IsTrustworthyHash(file.Hash) ? $"{path}?v={file.Hash.ToLowerInvariant()}" : path;
    }

    private static async Task<string> ComputeFileSha256Async(
        string path,
        CancellationToken cancellationToken,
        Action<long>? onBytesHashed = null)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 1024 * 1024,
            useAsync: true);
        return await ComputeSha256Async(stream, stream.Length, cancellationToken, onBytesHashed);
    }

    private static async Task<string> ComputeSha256Async(
        Stream stream,
        long length,
        CancellationToken cancellationToken,
        Action<long>? onBytesHashed = null)
    {
        using var sha = SHA256.Create();
        var buffer = new byte[(int)Math.Min(1024 * 1024, Math.Max(1L, length))];
        var remaining = length;
        long hashed = 0;
        while (remaining > 0)
        {
            var toRead = (int)Math.Min(buffer.Length, remaining);
            var read = await stream.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken);
            if (read == 0)
                break;

            sha.TransformBlock(buffer, 0, read, null, 0);
            remaining -= read;
            hashed += read;
            onBytesHashed?.Invoke(hashed);
        }

        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
    }

    private async Task DownloadChunkedFullFileAsync(
        FileEntry file,
        string localPath,
        int operationIndex,
        DownloadProgressAggregator progress,
        SemaphoreSlim downloadLimiter,
        CancellationToken cancellationToken)
    {
        var tempPath = $"{localPath}.chunks-{Guid.NewGuid():N}.tmp";
        var directory = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        try
        {
            await using (var initializer = new FileStream(
                             tempPath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.ReadWrite))
            {
                initializer.SetLength(file.Size);
            }
            long chunkDownloaded = 0;
            long chunkTotalDownloaded = 0;
            var chunkProgressBytes = new long[file.Chunks.Count];
            var chunkProgressSync = new object();

            void ReportChunkProgress(int chunkProgressIndex, long bytesDownloaded)
            {
                long currentDownloaded;
                lock (chunkProgressSync)
                {
                    var previous = chunkProgressBytes[chunkProgressIndex];
                    if (bytesDownloaded <= previous)
                        return;

                    chunkProgressBytes[chunkProgressIndex] = bytesDownloaded;
                    chunkTotalDownloaded += bytesDownloaded - previous;
                    currentDownloaded = chunkTotalDownloaded;
                }

                progress.Report(operationIndex, file.Path, currentDownloaded);
            }

            async Task DownloadChunkAsync(ChunkInfo chunk, int chunkProgressIndex)
            {
                // Pause takes effect between chunks: transfers already in flight finish,
                // no new chunk starts until the download is resumed.
                await WaitWhilePausedAsync(cancellationToken);
                await downloadLimiter.WaitAsync(cancellationToken);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await DownloadChunkWithVerificationAsync(
                        BuildRemotePath(file),
                        tempPath,
                        chunk,
                        file.Path,
                        new InlineProgress<long>(bytesDownloaded =>
                            ReportChunkProgress(chunkProgressIndex, bytesDownloaded)),
                        cancellationToken);

                    var currentDownloaded = Interlocked.Add(ref chunkDownloaded, chunk.Size);
                    progress.Report(operationIndex, file.Path, currentDownloaded);
                }
                finally
                {
                    downloadLimiter.Release();
                }
            }

            var tasks = file.Chunks
                .OrderBy(chunk => chunk.Offset)
                .Select(DownloadChunkAsync)
                .ToArray();
            await Task.WhenAll(tasks);

            // The size check and temp->final move (plus any antivirus scan the rename
            // triggers) can take a while on big archives; keep the UI in finalizing state.
            progress.ReportVerifying(operationIndex, file.Path);

            var finalizeStopwatch = Stopwatch.StartNew();
            var downloadedLength = new FileInfo(tempPath).Length;
            if (downloadedLength != file.Size)
                throw new InvalidDataException(
                    $"Downloaded file size mismatch for {file.Path}: expected {file.Size}, got {downloadedLength}");

            File.Move(tempPath, localPath, true);
            if (finalizeStopwatch.ElapsedMilliseconds > 1000)
            {
                _logger.LogInformation(
                    "Finalizing {Path} took {Seconds:0.0}s (size check + rename; antivirus scanning is the usual cause)",
                    file.Path,
                    finalizeStopwatch.Elapsed.TotalSeconds);
            }
        }
        catch
        {
            TryDelete(tempPath);
            throw;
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
                    await DownloadChunkWithVerificationAsync(
                        BuildRemotePath(remoteFile),
                        localPath,
                        chunk,
                        remoteFile.Path,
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

            // Changed chunks were already hash-verified as they arrived; a whole-file re-read is
            // only needed when the manifest lacks per-chunk hashes (HDD users would feel it).
            var changedChunksVerified = orderedChunks.All(chunk => IsTrustworthyHash(chunk.Hash));
            if (!changedChunksVerified && IsTrustworthyHash(remoteFile.Hash))
            {
                var patchedHash = await ComputeFileSha256Async(localPath, cancellationToken);
                if (!patchedHash.Equals(remoteFile.Hash, StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning(
                        "Patched file {Path} hash {Actual} != expected {Expected}; falling back to full download",
                        remoteFile.Path,
                        patchedHash,
                        remoteFile.Hash);
                    return false;
                }
            }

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

    private static async Task<IReadOnlyList<DownloadOperation>> GetDownloadOperationsAsync(
        GameManifest manifest,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        var localManifest = await LoadLocalManifestAsync(destinationPath, cancellationToken);
        var localFiles = localManifest?.Files.ToDictionary(
            file => file.Path,
            StringComparer.OrdinalIgnoreCase);

        var operations = new List<DownloadOperation>();
        foreach (var file in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var localPath = Path.Combine(destinationPath, file.Path);
            if (IsClientConfigFile(file.Path) && File.Exists(localPath))
                continue;

            if (!TryGetLocalLength(localPath, out var localLength))
            {
                operations.Add(DownloadOperation.Full(file));
                continue;
            }

            FileEntry? localFile = null;
            localFiles?.TryGetValue(file.Path, out localFile);
            if (localLength == file.Size)
            {
                if (localFile is not null &&
                    IsSameManifestFile(localFile, file))
                {
                    continue;
                }

                if (await ExistingFileMatchesRemoteHashAsync(file, localPath, cancellationToken))
                    continue;
            }

            if (localFile is null &&
                localLength == file.Size &&
                await LocalFileMatchesRemoteHashAsync(localPath, file, cancellationToken))
            {
                continue;
            }

            if (TryCreatePatchOperation(file, localFile, localLength, out var operation))
            {
                operations.Add(operation);
                continue;
            }

            operations.Add(DownloadOperation.Full(file));
        }

        return operations;
    }

    private static async Task<bool> LocalFileMatchesRemoteHashAsync(
        string localPath,
        FileEntry remoteFile,
        CancellationToken cancellationToken)
    {
        if (!IsTrustworthyHash(remoteFile.Hash))
            return false;

        try
        {
            var localHash = await ComputeFileSha256Async(localPath, cancellationToken);
            return localHash.Equals(remoteFile.Hash, StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsClientConfigFile(string relativePath)
    {
        return relativePath.Replace('\\', '/').Equals(ClientConfigFileName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryCreatePatchOperation(
        FileEntry remoteFile,
        FileEntry? localFile,
        long localLength,
        out DownloadOperation operation)
    {
        operation = DownloadOperation.Full(remoteFile);

        if (localFile is null ||
            localLength != localFile.Size ||
            !HasUsableChunks(localFile) ||
            !HasUsableChunks(remoteFile))
        {
            return false;
        }

        var changedChunks = remoteFile.Chunks
            .Where(chunk => !HasMatchingLocalChunk(localFile, chunk))
            .OrderBy(chunk => chunk.Offset)
            .ToList();

        if (changedChunks.Count == 0)
            return false;

        var changedBytes = changedChunks.Sum(chunk => chunk.Size);
        if (changedBytes >= remoteFile.Size)
            return false;

        // Reserve the full-file fallback size from the start. If the patch later fails
        // validation, the operation total must not expand and move visible progress backward.
        operation = DownloadOperation.Patch(remoteFile, localFile, changedChunks, remoteFile.Size);
        return true;
    }

    private static bool TryGetLocalLength(string localPath, out long localLength)
    {
        localLength = 0;
        if (!File.Exists(localPath))
            return false;

        try
        {
            localLength = new FileInfo(localPath).Length;
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsSameManifestFile(FileEntry localFile, FileEntry remoteFile)
    {
        return localFile.Size == remoteFile.Size &&
               localFile.Hash.Equals(remoteFile.Hash, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<bool> ExistingFileMatchesRemoteHashAsync(
        FileEntry remoteFile,
        string localPath,
        CancellationToken cancellationToken)
    {
        if (!IsTrustworthyHash(remoteFile.Hash))
            return false;

        try
        {
            var actualHash = await ComputeFileSha256Async(localPath, cancellationToken);
            return actualHash.Equals(remoteFile.Hash, StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool HasUsableChunks(FileEntry file)
    {
        if (file.Chunks.Count == 0)
            return false;

        return file.Chunks.All(chunk =>
            chunk.Size > 0 &&
            chunk.Offset >= 0 &&
            chunk.Offset + chunk.Size <= file.Size &&
            !string.IsNullOrWhiteSpace(chunk.Hash));
    }

    private static bool HasMatchingLocalChunk(FileEntry localFile, ChunkInfo remoteChunk)
    {
        var localChunk = localFile.Chunks.FirstOrDefault(chunk => chunk.Index == remoteChunk.Index);
        return localChunk is not null &&
               localChunk.Offset == remoteChunk.Offset &&
               localChunk.Size == remoteChunk.Size &&
               localChunk.Hash.Equals(remoteChunk.Hash, StringComparison.OrdinalIgnoreCase);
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

    private sealed class DownloadProgressAggregator
    {
        private const double SpeedSampleWindowSeconds = 0.5;
        private const double SpeedStagnationResetSeconds = 3;

        /// <summary>
        ///     Minimum interval between emitted progress events. Per-buffer reporting would
        ///     otherwise flood subscribers (and the WPF binding engine) with over a thousand
        ///     events per second; bookkeeping still happens on every call so no bytes are lost.
        /// </summary>
        private static readonly TimeSpan MinEmitInterval = TimeSpan.FromMilliseconds(100);

        private readonly object _sync = new();
        private readonly long[] _operationDownloadedBytes;
        private readonly long[] _operationTotalBytes;
        private readonly Action<DownloadProgress> _report;
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private readonly Stopwatch _emitStopwatch = Stopwatch.StartNew();
        private double _displaySpeedBytesPerSecond;
        private bool _hasEmitted;
        private bool _hasSpeedSample;
        private long _aggregateDownloaded;
        private long _lastReportedBytes;
        private long _speedWindowBytes;
        private double _speedWindowSeconds;
        private double _stagnantSeconds;
        private long _totalBytes;

        public DownloadProgressAggregator(
            IReadOnlyList<DownloadOperation> operations,
            Action<DownloadProgress> report)
        {
            _operationTotalBytes = operations
                .Select(operation => operation.BytesToDownload)
                .ToArray();
            _operationDownloadedBytes = new long[_operationTotalBytes.Length];
            _totalBytes = _operationTotalBytes.Sum();
            _report = report;
        }

        public void SetOperationTotal(int operationIndex, long totalBytes)
        {
            lock (_sync)
            {
                _totalBytes += totalBytes - _operationTotalBytes[operationIndex];
                _operationTotalBytes[operationIndex] = totalBytes;
            }
        }

        /// <summary>
        ///     Keep-alive while a downloaded file is being hash-verified: all of its bytes are
        ///     on disk but the disk re-read takes time. Reported as finalizing so the UI shows
        ///     activity instead of a stale file name and speed.
        /// </summary>
        public void ReportVerifying(int operationIndex, string fileName)
        {
            DownloadProgress progress;
            lock (_sync)
            {
                // Mid-download the other operations' byte reports keep the UI alive; this
                // keep-alive only matters once all bytes are in and would otherwise go silent.
                if (_totalBytes <= 0 || _aggregateDownloaded < _totalBytes)
                    return;

                if (_hasEmitted && _emitStopwatch.Elapsed < MinEmitInterval)
                    return;

                _hasEmitted = true;
                _emitStopwatch.Restart();
                progress = new DownloadProgress
                {
                    FileName = fileName,
                    BytesDownloaded = _aggregateDownloaded,
                    TotalBytes = _totalBytes,
                    SpeedBytesPerSecond = 0,
                    EstimatedTimeRemaining = TimeSpan.Zero,
                    IsFinalizing = true
                };
            }

            _report(progress);
        }

        public void Complete(int operationIndex, string fileName)
        {
            Report(operationIndex, fileName, _operationTotalBytes[operationIndex]);
        }

        public void ReportFinalizing()
        {
            DownloadProgress progress;
            lock (_sync)
            {
                if (_totalBytes <= 0)
                    return;

                for (var i = 0; i < _operationDownloadedBytes.Length; i++)
                    _operationDownloadedBytes[i] = _operationTotalBytes[i];

                _aggregateDownloaded = _totalBytes;
                _lastReportedBytes = _totalBytes;
                _stopwatch.Restart();
                progress = new DownloadProgress
                {
                    FileName = string.Empty,
                    BytesDownloaded = _totalBytes,
                    TotalBytes = _totalBytes,
                    SpeedBytesPerSecond = 0,
                    EstimatedTimeRemaining = TimeSpan.Zero,
                    IsFinalizing = true
                };
            }

            _report(progress);
        }

        public void Report(int operationIndex, string fileName, long bytesDownloaded)
        {
            DownloadProgress progress;
            lock (_sync)
            {
                var cappedBytes = Math.Clamp(bytesDownloaded, 0, _operationTotalBytes[operationIndex]);
                var previousBytes = _operationDownloadedBytes[operationIndex];
                var updatedBytes = Math.Max(previousBytes, cappedBytes);
                _operationDownloadedBytes[operationIndex] = updatedBytes;
                _aggregateDownloaded += updatedBytes - previousBytes;

                var aggregateDownloaded = _aggregateDownloaded;
                var isComplete = _totalBytes > 0 && aggregateDownloaded >= _totalBytes;
                var elapsed = _stopwatch.Elapsed.TotalSeconds;
                var delta = Math.Max(0, aggregateDownloaded - _lastReportedBytes);
                var speed = UpdateDisplaySpeed(delta, elapsed, isComplete);
                _lastReportedBytes = aggregateDownloaded;
                _stopwatch.Restart();

                if (!isComplete && _hasEmitted && _emitStopwatch.Elapsed < MinEmitInterval)
                    return;

                _hasEmitted = true;
                _emitStopwatch.Restart();

                var remaining = speed > 0 && _totalBytes > aggregateDownloaded
                    ? TimeSpan.FromSeconds((_totalBytes - aggregateDownloaded) / speed)
                    : TimeSpan.Zero;

                progress = new DownloadProgress
                {
                    FileName = fileName,
                    BytesDownloaded = aggregateDownloaded,
                    TotalBytes = _totalBytes,
                    SpeedBytesPerSecond = speed,
                    EstimatedTimeRemaining = remaining,
                    // Once every byte is in, the remaining work (chunk verifies, temp-file
                    // moves, AV scans) is finalization — show it as such instead of a stale
                    // "Downloading" with a frozen speed.
                    IsFinalizing = isComplete
                };
            }

            _report(progress);
        }

        private double UpdateDisplaySpeed(long deltaBytes, double elapsedSeconds, bool isTransferComplete)
        {
            if (deltaBytes <= 0)
            {
                // No new bytes: after a few seconds stop displaying the last known speed —
                // a frozen "16 MB/s" while nothing moves reads as a hang to the user.
                _stagnantSeconds += elapsedSeconds;
                if (_stagnantSeconds >= SpeedStagnationResetSeconds)
                {
                    _displaySpeedBytesPerSecond = 0;
                    _speedWindowBytes = 0;
                    _speedWindowSeconds = 0;
                }

                return _displaySpeedBytesPerSecond;
            }

            _stagnantSeconds = 0;
            _speedWindowBytes += deltaBytes;
            _speedWindowSeconds += elapsedSeconds;

            if (_speedWindowSeconds < SpeedSampleWindowSeconds &&
                (_hasSpeedSample || !isTransferComplete))
            {
                return _displaySpeedBytesPerSecond;
            }

            if (_speedWindowSeconds <= 0)
                return _displaySpeedBytesPerSecond;

            _displaySpeedBytesPerSecond = _speedWindowBytes / _speedWindowSeconds;
            _speedWindowBytes = 0;
            _speedWindowSeconds = 0;
            _hasSpeedSample = true;
            return _displaySpeedBytesPerSecond;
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

    private enum DownloadMode
    {
        Full,
        Patch
    }

    private sealed record DownloadOperation(
        FileEntry RemoteFile,
        FileEntry? LocalFile,
        DownloadMode Mode,
        IReadOnlyList<ChunkInfo> ChangedChunks,
        long BytesToDownload)
    {
        public static DownloadOperation Full(FileEntry remoteFile)
        {
            return new DownloadOperation(
                remoteFile,
                null,
                DownloadMode.Full,
                [],
                remoteFile.Size);
        }

        public static DownloadOperation Patch(
            FileEntry remoteFile,
            FileEntry localFile,
            IReadOnlyList<ChunkInfo> changedChunks,
            long bytesToDownload)
        {
            return new DownloadOperation(
                remoteFile,
                localFile,
                DownloadMode.Patch,
                changedChunks,
                bytesToDownload);
        }
    }
}
