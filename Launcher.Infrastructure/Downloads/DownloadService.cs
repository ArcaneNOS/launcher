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

            var operations = await GetDownloadOperationsAsync(manifest, destinationPath, downloadToken);

            var totalSize = operations.Sum(operation => operation.BytesToDownload);
            long downloadedSize = 0;

            foreach (var operation in operations)
            {
                downloadToken.ThrowIfCancellationRequested();

                while (_isPaused)
                {
                    downloadToken.ThrowIfCancellationRequested();
                    await Task.Delay(100, downloadToken);
                }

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
                        {
                            ReportProgress(new DownloadProgress
                            {
                                FileName = file.Path,
                                BytesDownloaded = downloadedSize + bytesDownloaded,
                                TotalBytes = totalSize
                            });
                        }),
                        downloadToken))
                {
                    downloadedSize += operation.BytesToDownload;
                    continue;
                }

                await DownloadFullFileAsync(
                    file,
                    localPath,
                    downloadedSize,
                    totalSize,
                    downloadToken);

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

    private async Task DownloadFullFileAsync(
        FileEntry file,
        string localPath,
        long downloadedSize,
        long totalSize,
        CancellationToken cancellationToken)
    {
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
            $"client/{file.Path}",
            localPath,
            progress,
            cancellationToken);

        var localHash = await ComputeFileHashAsync(localPath, cancellationToken);
        if (!localHash.Equals(file.Hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Hash mismatch for {file.Path}");
    }

    private async Task<bool> TryPatchFileAsync(
        FileEntry remoteFile,
        FileEntry localFile,
        string localPath,
        IReadOnlyList<ChunkInfo> changedChunks,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        var tempPath = $"{localPath}.patch-{Guid.NewGuid():N}.tmp";

        try
        {
            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            await CopyUnchangedChunksAsync(
                remoteFile,
                localPath,
                tempPath,
                changedChunks,
                cancellationToken);

            long downloaded = 0;
            foreach (var chunk in changedChunks.OrderBy(chunk => chunk.Offset))
            {
                cancellationToken.ThrowIfCancellationRequested();
                await _cloudStorage.DownloadChunkAsync(
                    $"client/{remoteFile.Path}",
                    tempPath,
                    chunk.Offset,
                    chunk.Size,
                    cancellationToken);

                downloaded += chunk.Size;
                progress?.Report(downloaded);
            }

            var patchedLength = new FileInfo(tempPath).Length;
            if (patchedLength != remoteFile.Size)
                throw new InvalidDataException(
                    $"Patched file size mismatch for {remoteFile.Path}: expected {remoteFile.Size}, got {patchedLength}");

            File.Move(tempPath, localPath, true);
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
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static async Task CopyUnchangedChunksAsync(
        FileEntry remoteFile,
        string localPath,
        string tempPath,
        IReadOnlyList<ChunkInfo> changedChunks,
        CancellationToken cancellationToken)
    {
        var changedIndexes = changedChunks
            .Select(chunk => chunk.Index)
            .ToHashSet();

        await using var source = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using var target = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        target.SetLength(remoteFile.Size);

        foreach (var chunk in remoteFile.Chunks.OrderBy(chunk => chunk.Offset))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (changedIndexes.Contains(chunk.Index))
                continue;

            source.Seek(chunk.Offset, SeekOrigin.Begin);
            target.Seek(chunk.Offset, SeekOrigin.Begin);
            await CopyExactBytesAsync(source, target, chunk.Size, cancellationToken);
        }
    }

    private static async Task CopyExactBytesAsync(
        Stream source,
        Stream target,
        long bytesToCopy,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        var remaining = bytesToCopy;

        while (remaining > 0)
        {
            var readSize = (int)Math.Min(buffer.Length, remaining);
            var read = await source.ReadAsync(buffer.AsMemory(0, readSize), cancellationToken);
            if (read == 0)
                throw new EndOfStreamException("Local file ended before unchanged chunk bytes could be copied.");

            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            remaining -= read;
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

    private static async Task<string> ComputeFileHashAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        using var sha256 = SHA256.Create();
        await using var stream = File.OpenRead(filePath);
        var hash = await sha256.ComputeHashAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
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
