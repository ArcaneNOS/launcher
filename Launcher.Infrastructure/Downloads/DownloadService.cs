using System.Diagnostics;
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
    private const int MinimumParallelDownloads = 8;
    private const int MaximumParallelDownloads = 32;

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

            var operations = await GetDownloadOperationsAsync(manifest, destinationPath, downloadToken);

            var parallelDownloads = ResolveParallelDownloads();
            using var downloadLimiter = new SemaphoreSlim(parallelDownloads);
            var progress = new DownloadProgressAggregator(operations, ReportProgress);

            var downloadTasks = operations
                .Select((operation, index) => ProcessOperationAsync(
                    operation,
                    index,
                    destinationPath,
                    progress,
                    downloadLimiter,
                    downloadToken))
                .ToArray();
            await Task.WhenAll(downloadTasks);

            downloadToken.ThrowIfCancellationRequested();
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
            progress.SetOperationTotal(operationIndex, file.Size);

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
        while (_isPaused)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(100, cancellationToken);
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
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Parallel chunk download failed for {Path}; falling back to full file download", file.Path);
                await DownloadFullFileStreamAsync(file, localPath, progress, downloadLimiter, cancellationToken);
            }
        }
        else
        {
            await DownloadFullFileStreamAsync(file, localPath, progress, downloadLimiter, cancellationToken);
        }

        VerifyDownloadedFileSize(file, localPath);
    }

    private async Task DownloadFullFileStreamAsync(
        FileEntry file,
        string localPath,
        IProgress<DownloadProgress>? progress,
        SemaphoreSlim downloadLimiter,
        CancellationToken cancellationToken)
    {
        await downloadLimiter.WaitAsync(cancellationToken);
        try
        {
            await _cloudStorage.DownloadFileAsync(
                $"client/{file.Path}",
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
            var chunkProgressBytes = new long[file.Chunks.Count];
            var chunkProgressSync = new object();

            void ReportChunkProgress(int chunkProgressIndex, long bytesDownloaded)
            {
                lock (chunkProgressSync)
                {
                    chunkProgressBytes[chunkProgressIndex] = Math.Max(
                        chunkProgressBytes[chunkProgressIndex],
                        bytesDownloaded);
                    var currentDownloaded = chunkProgressBytes.Sum();
                    progress.Report(operationIndex, file.Path, currentDownloaded);
                }
            }

            async Task DownloadChunkAsync(ChunkInfo chunk, int chunkProgressIndex)
            {
                await downloadLimiter.WaitAsync(cancellationToken);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await _cloudStorage.DownloadChunkAsync(
                        $"client/{file.Path}",
                        tempPath,
                        chunk.Offset,
                        chunk.Size,
                        cancellationToken,
                        new InlineProgress<long>(bytesDownloaded =>
                            ReportChunkProgress(chunkProgressIndex, bytesDownloaded)));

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

            var downloadedLength = new FileInfo(tempPath).Length;
            if (downloadedLength != file.Size)
                throw new InvalidDataException(
                    $"Downloaded file size mismatch for {file.Path}: expected {file.Size}, got {downloadedLength}");

            File.Move(tempPath, localPath, true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private static int ResolveParallelDownloads()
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
            var chunkProgressBytes = new long[orderedChunks.Length];
            var chunkProgressSync = new object();

            void ReportPatchProgress(int chunkProgressIndex, long bytesDownloaded)
            {
                lock (chunkProgressSync)
                {
                    chunkProgressBytes[chunkProgressIndex] = Math.Max(
                        chunkProgressBytes[chunkProgressIndex],
                        bytesDownloaded);
                    progress?.Report(chunkProgressBytes.Sum());
                }
            }

            async Task DownloadChangedChunkAsync(ChunkInfo chunk, int chunkProgressIndex)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await downloadLimiter.WaitAsync(cancellationToken);
                try
                {
                    await _cloudStorage.DownloadChunkAsync(
                        $"client/{remoteFile.Path}",
                        localPath,
                        chunk.Offset,
                        chunk.Size,
                        cancellationToken,
                        new InlineProgress<long>(bytesDownloaded =>
                            ReportPatchProgress(chunkProgressIndex, bytesDownloaded)));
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
            if (!TryGetLocalLength(localPath, out var localLength))
            {
                operations.Add(DownloadOperation.Full(file));
                continue;
            }

            FileEntry? localFile = null;
            localFiles?.TryGetValue(file.Path, out localFile);
            if (localLength == file.Size &&
                localFile is not null &&
                IsSameManifestFile(localFile, file))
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

        operation = DownloadOperation.Patch(remoteFile, localFile, changedChunks, changedBytes);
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
        private readonly object _sync = new();
        private readonly long[] _operationDownloadedBytes;
        private readonly long[] _operationTotalBytes;
        private readonly Action<DownloadProgress> _report;
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private long _lastReportedBytes;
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

        public void Complete(int operationIndex, string fileName)
        {
            Report(operationIndex, fileName, _operationTotalBytes[operationIndex]);
        }

        public void Report(int operationIndex, string fileName, long bytesDownloaded)
        {
            DownloadProgress progress;
            lock (_sync)
            {
                var cappedBytes = Math.Clamp(bytesDownloaded, 0, _operationTotalBytes[operationIndex]);
                _operationDownloadedBytes[operationIndex] = Math.Max(
                    _operationDownloadedBytes[operationIndex],
                    cappedBytes);

                var aggregateDownloaded = _operationDownloadedBytes.Sum();
                var elapsed = _stopwatch.Elapsed.TotalSeconds;
                var delta = Math.Max(0, aggregateDownloaded - _lastReportedBytes);
                var speed = elapsed > 0 ? delta / elapsed : 0;
                _lastReportedBytes = aggregateDownloaded;
                _stopwatch.Restart();

                var remaining = speed > 0 && _totalBytes > aggregateDownloaded
                    ? TimeSpan.FromSeconds((_totalBytes - aggregateDownloaded) / speed)
                    : TimeSpan.Zero;

                progress = new DownloadProgress
                {
                    FileName = fileName,
                    BytesDownloaded = aggregateDownloaded,
                    TotalBytes = _totalBytes,
                    SpeedBytesPerSecond = speed,
                    EstimatedTimeRemaining = remaining
                };
            }

            _report(progress);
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
