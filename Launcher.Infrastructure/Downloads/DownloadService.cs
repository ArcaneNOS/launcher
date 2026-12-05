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
    private static readonly HashSet<string> IntegrityCriticalFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Arcane.exe",
        "EWSF.EWS",
        "arcane_sdk_dll.dll",
        "arcane-sdk-host.exe",
        "arcane-crash-reporter.exe"
    };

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
        if (TryGetLocalLength(partialPath, out var completedPartialLength) &&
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

        if (!TryGetLocalLength(partialPath, out var downloadedLength) ||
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
        if (!TryGetLocalLength(localPath, out var localLength) ||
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
        return RequiresContentValidation(file.Path)
            ? LocalFileMatchesManifestHashAsync(localPath, file.Hash, cancellationToken)
            : Task.FromResult(true);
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
        var escaped = string.Join("/", file.Path.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));
        var path = $"client/{escaped}";
        return IsTrustworthyHash(file.Hash) ? $"{path}?v={file.Hash.ToLowerInvariant()}" : path;
    }

    private static string BuildPartialDownloadPath(FileEntry file, string localPath)
    {
        var revision = IsTrustworthyHash(file.Hash)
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

            var localPath = GameInstallFiles.Resolve(destinationPath, file.Path);
            if (IsClientConfigFile(file.Path) && File.Exists(localPath))
                continue;

            if (!TryGetLocalLength(localPath, out var localLength))
            {
                operations.Add(DownloadOperation.Full(file));
                continue;
            }

            FileEntry? localFile = null;
            localFiles?.TryGetValue(file.Path, out localFile);
            if (localFile is null)
            {
                // A failed initial install never reaches DownloadCompleted, so manifest.json is
                // not saved even though many files may already be complete. Repair must hash and
                // reuse those files; otherwise every click starts the whole install over.
                if (localLength == file.Size &&
                    await LocalFileMatchesManifestHashAsync(localPath, file.Hash, cancellationToken))
                {
                    continue;
                }

                operations.Add(DownloadOperation.Full(file));
                continue;
            }

            if (localLength == file.Size && IsSameManifestFile(localFile, file))
            {
                if (!RequiresContentValidation(file.Path) ||
                    await LocalFileMatchesManifestHashAsync(localPath, file.Hash, cancellationToken))
                {
                    continue;
                }

                operations.Add(DownloadOperation.Full(file));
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

    private static bool IsClientConfigFile(string relativePath)
    {
        return relativePath.Replace('\\', '/').Equals(ClientConfigFileName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool RequiresContentValidation(string relativePath) =>
        IntegrityCriticalFiles.Contains(relativePath.Replace('\\', '/'));

    private static async Task<bool> LocalFileMatchesManifestHashAsync(
        string path,
        string expectedHash,
        CancellationToken cancellationToken)
    {
        if (!IsTrustworthyHash(expectedHash))
            return false;

        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 1024 * 1024,
                useAsync: true);
            var hash = await SHA256.HashDataAsync(stream, cancellationToken);
            return Convert.ToHexString(hash).Equals(expectedHash, StringComparison.OrdinalIgnoreCase);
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
        ///     Marks the short atomic-replace phase after all network bytes have arrived so the
        ///     UI does not display a stale transfer speed while the filesystem finalizes the file.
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
