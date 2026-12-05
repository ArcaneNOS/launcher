using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;
using Launcher.Domain.Manifests;
using Launcher.Domain.Settings;
using Launcher.Infrastructure.Downloads;
using Launcher.Infrastructure.Game;
using Launcher.Infrastructure.Gameforge;

namespace Launcher.Tests.Downloads;

public sealed class DownloadServiceTests : IDisposable
{
    private readonly string _installPath = Path.Combine(Path.GetTempPath(), "ArcaneDownloadTests", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("assets//icons.png")]
    [InlineData("assets/../icons.png")]
    [InlineData("launcher.config.json")]
    [InlineData("aux.txt")]
    public async Task RejectsInvalidManifestBeforeWritingGameFiles(string name)
    {
        var storage = new RecordingCloudStorageService([1]);
        var service = new DownloadService(storage);
        Exception? error = null;
        service.DownloadFailed += (_, exception) => error = exception;
        var manifest = new GameManifest { Files = [new FileEntry { Path = name, Size = 1 }] };

        await service.StartDownloadAsync(manifest, _installPath);

        Assert.IsType<InvalidDataException>(error);
        Assert.False(storage.DownloadFileCalled);
        Assert.False(Directory.Exists(_installPath));
    }

    [Fact]
    public async Task CancelKeepsOwnershipUntilTheInFlightTransferExits()
    {
        var storage = new DrainingStorage();
        var service = new DownloadService(storage);
        var manifest = new GameManifest { Files = [new FileEntry { Path = "payload.bin", Size = 1 }] };
        var first = service.StartDownloadAsync(manifest, _installPath);
        try
        {
            await storage.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await service.CancelDownloadAsync();
            Assert.True(service.IsDownloading);
            await service.StartDownloadAsync(manifest, _installPath).WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(1, storage.Calls);
        }
        finally
        {
            storage.Release.TrySetResult();
            await first;
        }
        Assert.False(service.IsDownloading);
    }

    [Fact]
    public async Task StartDownloadAsyncReportsFailureInsteadOfCompletionWhenCancelled()
    {
        var service = new DownloadService(new FakeCloudStorageService());
        var manifest = new GameManifest
        {
            Files =
            [
                new FileEntry { Path = "client.exe", Hash = "unused", Size = 1 }
            ]
        };
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var completed = false;
        Exception? failed = null;
        service.DownloadCompleted += (_, _) => completed = true;
        service.DownloadFailed += (_, ex) => failed = ex;

        await service.StartDownloadAsync(manifest, _installPath, cancellation.Token);

        Assert.False(completed);
        Assert.IsType<OperationCanceledException>(failed);
    }

    [Fact]
    public async Task StartDownloadAsyncReportsCheckingFilesBeforeDownloadingFirstFile()
    {
        var fileContents = Encoding.UTF8.GetBytes("payload");
        var storage = new RecordingCloudStorageService(fileContents);
        var service = new DownloadService(storage);
        var progressEvents = new List<DownloadProgress>();
        service.ProgressChanged += (_, progress) =>
        {
            progressEvents.Add(progress);
            storage.MarkProgressReported();
        };
        var manifest = new GameManifest
        {
            Files =
            [
                new FileEntry
                {
                    Path = "client.exe",
                    Hash = Convert.ToHexString(SHA256.HashData(fileContents)).ToLowerInvariant(),
                    Size = fileContents.Length
                }
            ],
            TotalSize = fileContents.Length
        };

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.True(storage.ProgressWasReportedBeforeDownload);
        Assert.NotEmpty(progressEvents);
        Assert.Equal("Checking files", progressEvents[0].FileName);
        Assert.Equal(fileContents.Length, progressEvents[0].TotalBytes);
        Assert.EndsWith(".arcane-239f59ed55e737c7.part", storage.LastDownloadPath, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_installPath, "client.exe")));
        Assert.False(File.Exists(storage.LastDownloadPath));
    }

    [Fact]
    public async Task StartDownloadAsyncSkipsCurrentManifestFilesWithoutHashingExistingPayloads()
    {
        Directory.CreateDirectory(_installPath);
        var fileContents = Encoding.UTF8.GetBytes("payload");
        var localPath = Path.Combine(_installPath, "client.exe");
        await File.WriteAllBytesAsync(localPath, fileContents);
        var manifest = new GameManifest
        {
            Version = "1.0.0",
            Files =
            [
                new FileEntry
                {
                    Path = "client.exe",
                    Hash = Convert.ToHexString(SHA256.HashData(fileContents)).ToLowerInvariant(),
                    Size = fileContents.Length
                }
            ],
            TotalSize = fileContents.Length
        };
        await File.WriteAllTextAsync(
            Path.Combine(_installPath, "manifest.json"),
            JsonSerializer.Serialize(manifest));

        await using var lockedFile = new FileStream(localPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var storage = new RecordingCloudStorageService(fileContents);
        var service = new DownloadService(storage);
        var completed = false;
        Exception? failed = null;
        service.DownloadCompleted += (_, _) => completed = true;
        service.DownloadFailed += (_, ex) => failed = ex;

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.True(completed);
        Assert.Null(failed);
        Assert.False(storage.DownloadFileCalled);
    }

    [Fact]
    public async Task StartDownloadAsyncReplacesCriticalFileWhenSavedManifestMatchesButPayloadDoesNot()
    {
        Directory.CreateDirectory(_installPath);
        var currentContents = Encoding.UTF8.GetBytes("current!");
        var staleContents = Encoding.UTF8.GetBytes("stale!!!");
        var localPath = Path.Combine(_installPath, "Arcane.exe");
        await File.WriteAllBytesAsync(localPath, staleContents);
        var manifest = new GameManifest
        {
            Version = "1.0.0",
            Files =
            [
                new FileEntry
                {
                    Path = "Arcane.exe",
                    Hash = Convert.ToHexString(SHA256.HashData(currentContents)).ToLowerInvariant(),
                    Size = currentContents.Length
                }
            ],
            TotalSize = currentContents.Length
        };
        await File.WriteAllTextAsync(
            Path.Combine(_installPath, "manifest.json"),
            JsonSerializer.Serialize(manifest));
        var storage = new RecordingCloudStorageService(currentContents);
        var service = new DownloadService(storage);

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.True(storage.DownloadFileCalled);
        Assert.Equal(currentContents, await File.ReadAllBytesAsync(localPath));
    }

    [Fact]
    public async Task StartDownloadAsyncPromotesCompletedCriticalPartialWithoutRestartingDownload()
    {
        Directory.CreateDirectory(_installPath);
        var contents = Encoding.UTF8.GetBytes("complete SDK payload");
        var hash = Sha256Hex(contents);
        var localPath = Path.Combine(_installPath, "arcane-sdk-host.exe");
        var partialPath = $"{localPath}.arcane-{hash[..16]}.part";
        await File.WriteAllBytesAsync(partialPath, contents);
        var manifest = new GameManifest
        {
            Version = "1.0.0",
            Files =
            [
                new FileEntry
                {
                    Path = "arcane-sdk-host.exe",
                    Hash = hash,
                    Size = contents.Length
                }
            ],
            TotalSize = contents.Length
        };
        var storage = new RecordingCloudStorageService(contents);
        var service = new DownloadService(storage);

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.False(storage.DownloadFileCalled);
        Assert.Equal(contents, await File.ReadAllBytesAsync(localPath));
        Assert.False(File.Exists(partialPath));
    }

    [Fact]
    public async Task StartDownloadAsyncReplacesUntrustedSameSizedFileWhenLocalManifestIsMissing()
    {
        Directory.CreateDirectory(_installPath);
        var fileContents = Encoding.UTF8.GetBytes("payload");
        var localPath = Path.Combine(_installPath, "NostaleData", "ms.pak");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllBytesAsync(localPath, Encoding.UTF8.GetBytes("stale!!"));
        var manifest = new GameManifest
        {
            Version = "new",
            Files =
            [
                new FileEntry
                {
                    Path = "NostaleData/ms.pak",
                    Hash = Sha256Hex(fileContents),
                    Size = fileContents.Length
                }
            ],
            TotalSize = fileContents.Length
        };

        var storage = new RecordingCloudStorageService(fileContents);
        var service = new DownloadService(storage);
        var completed = false;
        Exception? failed = null;
        service.DownloadCompleted += (_, _) => completed = true;
        service.DownloadFailed += (_, ex) => failed = ex;

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.True(completed);
        Assert.Null(failed);
        Assert.True(storage.DownloadFileCalled);
        Assert.Equal(fileContents, await File.ReadAllBytesAsync(localPath));
    }

    [Fact]
    public async Task StartDownloadAsyncSkipsVerifiedExistingFileWhenLocalManifestIsMissing()
    {
        Directory.CreateDirectory(_installPath);
        var fileContents = Encoding.UTF8.GetBytes("payload");
        var localPath = Path.Combine(_installPath, "NostaleData", "ms.pak");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllBytesAsync(localPath, fileContents);
        var manifest = new GameManifest
        {
            Version = "new",
            Files =
            [
                new FileEntry
                {
                    Path = "NostaleData/ms.pak",
                    Hash = Sha256Hex(fileContents),
                    Size = fileContents.Length
                }
            ],
            TotalSize = fileContents.Length
        };
        var storage = new RecordingCloudStorageService(fileContents);
        var service = new DownloadService(storage);

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.False(storage.DownloadFileCalled);
        Assert.Equal(fileContents, await File.ReadAllBytesAsync(localPath));
    }

    [Fact]
    public async Task StartDownloadAsyncContinuesRevisionPartialWhenLocalManifestIsMissing()
    {
        Directory.CreateDirectory(_installPath);
        var contents = Encoding.UTF8.GetBytes("complete SDK payload");
        var hash = Sha256Hex(contents);
        var localPath = Path.Combine(_installPath, "arcane-sdk-host.exe");
        var partialPath = $"{localPath}.arcane-{hash[..16]}.part";
        await File.WriteAllBytesAsync(partialPath, contents[..5]);
        var manifest = new GameManifest
        {
            Version = "new",
            Files =
            [
                new FileEntry
                {
                    Path = "arcane-sdk-host.exe",
                    Hash = hash,
                    Size = contents.Length
                }
            ],
            TotalSize = contents.Length
        };
        var storage = new ResumingCloudStorageService(contents);
        var service = new DownloadService(storage);

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.Equal(5, storage.ExistingLengthAtDownload);
        Assert.Equal(contents, await File.ReadAllBytesAsync(localPath));
        Assert.False(File.Exists(partialPath));
    }

    [Fact]
    public async Task StartDownloadAsyncDoesNotOverwriteExistingConfigDat()
    {
        Directory.CreateDirectory(_installPath);
        var localConfig = Encoding.ASCII.GetBytes("player config");
        var remoteConfig = Encoding.ASCII.GetBytes("default config");
        await File.WriteAllBytesAsync(Path.Combine(_installPath, "Config.dat"), localConfig);
        var manifest = new GameManifest
        {
            Version = "new",
            Files =
            [
                new FileEntry
                {
                    Path = "Config.dat",
                    Hash = Sha256Hex(remoteConfig),
                    Size = remoteConfig.Length
                }
            ],
            TotalSize = remoteConfig.Length
        };
        var storage = new RecordingCloudStorageService(remoteConfig);
        var service = new DownloadService(storage);
        var completed = false;
        Exception? failed = null;
        service.DownloadCompleted += (_, _) => completed = true;
        service.DownloadFailed += (_, ex) => failed = ex;

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.True(completed);
        Assert.Null(failed);
        Assert.False(storage.DownloadFileCalled);
        Assert.Equal(localConfig, await File.ReadAllBytesAsync(Path.Combine(_installPath, "Config.dat")));
    }

    [Fact]
    public async Task StartDownloadAsyncDownloadsOnlyChangedManifestChunks()
    {
        Directory.CreateDirectory(_installPath);
        var oldContents = Encoding.ASCII.GetBytes("aaabbbccc");
        var newContents = Encoding.ASCII.GetBytes("aaaXXXccc");
        var localPath = Path.Combine(_installPath, "data.bin");
        await File.WriteAllBytesAsync(localPath, oldContents);
        var oldManifest = new GameManifest
        {
            Version = "old",
            Files =
            [
                CreateChunkedFileEntry("data.bin", oldContents, 3)
            ],
            TotalSize = oldContents.Length
        };
        await File.WriteAllTextAsync(
            Path.Combine(_installPath, "manifest.json"),
            JsonSerializer.Serialize(oldManifest));
        var newManifest = new GameManifest
        {
            Version = "new",
            Files =
            [
                CreateChunkedFileEntry("data.bin", newContents, 3)
            ],
            TotalSize = newContents.Length
        };
        var storage = new ChunkRecordingCloudStorageService(newContents);
        var service = new DownloadService(storage);
        var completed = false;
        Exception? failed = null;
        service.DownloadCompleted += (_, _) => completed = true;
        service.DownloadFailed += (_, ex) => failed = ex;

        await service.StartDownloadAsync(newManifest, _installPath, CancellationToken.None);

        Assert.True(completed);
        Assert.Null(failed);
        Assert.False(storage.DownloadFileCalled);
        var chunk = Assert.Single(storage.DownloadedChunks);
        // The manifest file hash rides along as a version param so the CDN edge cache key
        // changes whenever the content does.
        Assert.Equal($"client/data.bin?v={newManifest.Files[0].Hash}", chunk.RemotePath);
        Assert.Equal(3, chunk.Offset);
        Assert.Equal(3, chunk.Length);
        Assert.Equal(newContents, await File.ReadAllBytesAsync(localPath));
    }

    [Fact]
    public async Task StartDownloadAsyncPatchesChangedChunksInPlaceWithoutRebuildingArchive()
    {
        Directory.CreateDirectory(_installPath);
        var oldContents = Encoding.ASCII.GetBytes("aaabbbccc");
        var newContents = Encoding.ASCII.GetBytes("aaaXXXccc");
        var localPath = Path.Combine(_installPath, "data.bin");
        await File.WriteAllBytesAsync(localPath, oldContents);
        var oldManifest = new GameManifest
        {
            Version = "old",
            Files =
            [
                CreateChunkedFileEntry("data.bin", oldContents, 3)
            ],
            TotalSize = oldContents.Length
        };
        await File.WriteAllTextAsync(
            Path.Combine(_installPath, "manifest.json"),
            JsonSerializer.Serialize(oldManifest));
        var newManifest = new GameManifest
        {
            Version = "new",
            Files =
            [
                CreateChunkedFileEntry("data.bin", newContents, 3)
            ],
            TotalSize = newContents.Length
        };
        var storage = new ChunkRecordingCloudStorageService(newContents);
        var service = new DownloadService(storage);

        await service.StartDownloadAsync(newManifest, _installPath, CancellationToken.None);

        var chunk = Assert.Single(storage.DownloadedChunks);
        Assert.Equal(localPath, chunk.LocalPath);
        Assert.Equal(newContents, await File.ReadAllBytesAsync(localPath));
    }

    [Fact]
    public async Task StartDownloadAsyncUsesOneFullStreamForMissingChunkedFile()
    {
        Directory.CreateDirectory(_installPath);
        var contents = Encoding.ASCII.GetBytes("aaaabbbbccccddddeeeeffffgggghhhh");
        var manifest = new GameManifest
        {
            Version = "new",
            Files =
            [
                CreateChunkedFileEntry("large.bin", contents, 4)
            ],
            TotalSize = contents.Length
        };
        var storage = new ParallelChunkRecordingCloudStorageService(contents);
        var service = new DownloadService(storage);
        var completed = false;
        Exception? failed = null;
        service.DownloadCompleted += (_, _) => completed = true;
        service.DownloadFailed += (_, ex) => failed = ex;

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.True(completed);
        Assert.Null(failed);
        Assert.True(storage.DownloadFileCalled);
        Assert.Equal(0, storage.MaxConcurrentChunks);
        Assert.Equal(contents, await File.ReadAllBytesAsync(Path.Combine(_installPath, "large.bin")));
    }

    [Fact]
    public async Task StartDownloadAsyncDoesNotCreateChunkTempsForFullDownloads()
    {
        Directory.CreateDirectory(_installPath);
        var contents = Encoding.ASCII.GetBytes("chunked payload");
        var parallelism = Math.Clamp(Environment.ProcessorCount * 2, 8, 32);
        var fileCount = parallelism + 5;
        var manifest = new GameManifest
        {
            Version = "new",
            Files = Enumerable.Range(0, fileCount)
                .Select(index => CreateChunkedFileEntry($"data/file-{index:00}.bin", contents, contents.Length))
                .ToList(),
            TotalSize = contents.Length * fileCount
        };
        var storage = new BlockingChunkCloudStorageService(parallelism);
        var service = new DownloadService(storage);
        using var cancellation = new CancellationTokenSource();

        var download = service.StartDownloadAsync(manifest, _installPath, cancellation.Token);
        await storage.WaitForStartedTransfersAsync(TimeSpan.FromSeconds(5));

        var tempFiles = Directory.EnumerateFiles(_installPath, "*.chunks-*.tmp", SearchOption.AllDirectories).ToArray();
        Assert.Empty(tempFiles);

        cancellation.Cancel();
        await download;
    }

    [Fact]
    public async Task StartDownloadAsyncUsesConfiguredParallelDownloadsForFullFiles()
    {
        Directory.CreateDirectory(_installPath);
        var contents = Encoding.ASCII.GetBytes("chunked payload");
        const int configuredParallelism = 3;
        var fileCount = configuredParallelism + 5;
        var manifest = new GameManifest
        {
            Version = "new",
            Files = Enumerable.Range(0, fileCount)
                .Select(index => CreateChunkedFileEntry($"data/file-{index:00}.bin", contents, contents.Length))
                .ToList(),
            TotalSize = contents.Length * fileCount
        };
        var storage = new BlockingChunkCloudStorageService(configuredParallelism);
        var service = new DownloadService(
            storage,
            settingsRepository: new FakeSettingsRepository(_installPath, configuredParallelism));
        using var cancellation = new CancellationTokenSource();

        var download = service.StartDownloadAsync(manifest, _installPath, cancellation.Token);
        await storage.WaitForStartedTransfersAsync(TimeSpan.FromSeconds(5));

        var tempFiles = Directory.EnumerateFiles(_installPath, "*.chunks-*.tmp", SearchOption.AllDirectories).ToArray();
        Assert.Empty(tempFiles);

        cancellation.Cancel();
        await download;
    }

    [Fact]
    public async Task StartDownloadAsyncDeletesStaleChunkTempsBeforePlanningOperations()
    {
        var staleDirectory = Path.Combine(_installPath, "data");
        Directory.CreateDirectory(staleDirectory);
        var staleTemp = Path.Combine(staleDirectory, "old.bin.chunks-deadbeef.tmp");
        await File.WriteAllTextAsync(staleTemp, "stale");
        var contents = Encoding.ASCII.GetBytes("ok");
        var manifest = new GameManifest
        {
            Version = "new",
            Files =
            [
                new FileEntry
                {
                    Path = "data/current.bin",
                    Hash = Sha256Hex(contents),
                    Size = contents.Length
                }
            ],
            TotalSize = contents.Length
        };
        var service = new DownloadService(new RecordingCloudStorageService(contents));

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.False(File.Exists(staleTemp));
    }

    [Fact]
    public async Task StartDownloadAsyncSmoothsSpeedAcrossTinyTailProgressUpdates()
    {
        Directory.CreateDirectory(_installPath);
        var contents = new byte[(1024 * 1024) + 1];
        var manifest = new GameManifest
        {
            Version = "new",
            Files =
            [
                CreateChunkedFileEntry("large.bin", contents, contents.Length)
            ],
            TotalSize = contents.Length
        };
        var storage = new SlowTailChunkCloudStorageService(contents);
        var service = new DownloadService(storage);
        var progressEvents = new List<DownloadProgress>();
        service.ProgressChanged += (_, progress) => progressEvents.Add(progress);

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        var completedFileProgress = progressEvents
            .Where(progress => progress.FileName == "large.bin" &&
                               progress.BytesDownloaded == progress.TotalBytes)
            .Last();
        Assert.True(
            completedFileProgress.SpeedBytesPerSecond > 1024 * 512,
            $"Expected smoothed speed to stay useful, got {completedFileProgress.FormattedSpeed}.");
    }

    [Fact]
    public async Task StartDownloadAsyncReportsFinalizingAfterAllBytesAreDownloaded()
    {
        Directory.CreateDirectory(_installPath);
        var contents = Encoding.ASCII.GetBytes("payload");
        var manifest = new GameManifest
        {
            Version = "new",
            Files =
            [
                CreateChunkedFileEntry("client.exe", contents, contents.Length)
            ],
            TotalSize = contents.Length
        };
        var storage = new ParallelChunkRecordingCloudStorageService(contents);
        var service = new DownloadService(storage);
        var progressEvents = new List<DownloadProgress>();
        service.ProgressChanged += (_, progress) => progressEvents.Add(progress);

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        // Every event from the moment all bytes are in is part of finalization; the stream
        // must end on a finalizing event covering the full payload.
        var finalizing = progressEvents.Last();
        Assert.True(finalizing.IsFinalizing);
        Assert.Equal(contents.Length, finalizing.BytesDownloaded);
        Assert.Equal(contents.Length, finalizing.TotalBytes);
        Assert.Equal(0, finalizing.SpeedBytesPerSecond);
        Assert.DoesNotContain(progressEvents, progress =>
            progress.IsFinalizing && progress.BytesDownloaded < progress.TotalBytes);
    }

    [Fact]
    public async Task StartDownloadAsyncDoesNotRejectDownloadedFilesWithMismatchedHash()
    {
        var fileContents = Encoding.UTF8.GetBytes("payload");
        var storage = new RecordingCloudStorageService(fileContents);
        var service = new DownloadService(storage);
        var manifest = new GameManifest
        {
            Files =
            [
                new FileEntry
                {
                    Path = "client.exe",
                    Hash = "intentionally-wrong",
                    Size = fileContents.Length
                }
            ],
            TotalSize = fileContents.Length
        };
        var completed = false;
        Exception? failed = null;
        service.DownloadCompleted += (_, _) => completed = true;
        service.DownloadFailed += (_, ex) => failed = ex;

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.True(completed);
        Assert.Null(failed);
        Assert.Equal(fileContents, await File.ReadAllBytesAsync(Path.Combine(_installPath, "client.exe")));
    }

    [Fact]
    public async Task StartDownloadAsyncRetriesTransformedFullResponseAsExactRange()
    {
        var expectedContents = Enumerable.Range(0, 3580)
            .Select(index => (byte)(index % 251))
            .ToArray();
        var transformedContents = expectedContents
            .Concat(Enumerable.Repeat((byte)'X', 504))
            .ToArray();
        var storage = new TransformedFullResponseCloudStorageService(
            transformedContents,
            expectedContents);
        var service = new DownloadService(storage);
        var manifest = new GameManifest
        {
            Version = "field-regression",
            Files =
            [
                new FileEntry
                {
                    Path = "NostaleData/TutorialData/CZ_t01_basicmove.html",
                    Hash = Sha256Hex(expectedContents),
                    Size = expectedContents.Length
                }
            ],
            TotalSize = expectedContents.Length
        };
        var completed = false;
        Exception? failed = null;
        service.DownloadCompleted += (_, _) => completed = true;
        service.DownloadFailed += (_, ex) => failed = ex;

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.True(completed);
        Assert.Null(failed);
        Assert.Equal(1, storage.FullDownloadCount);
        var range = Assert.Single(storage.DownloadedRanges);
        Assert.Equal(0, range.Offset);
        Assert.Equal(expectedContents.Length, range.Length);
        Assert.Equal(
            expectedContents,
            await File.ReadAllBytesAsync(Path.Combine(
                _installPath,
                "NostaleData",
                "TutorialData",
                "CZ_t01_basicmove.html")));
    }

    [Fact]
    public async Task StartDownloadAsyncRejectsWrongFullFileLength()
    {
        Directory.CreateDirectory(_installPath);
        var contents = Encoding.ASCII.GetBytes("aaaabbbbccccdddd");
        var manifest = new GameManifest
        {
            Version = "new",
            Files =
            [
                CreateChunkedFileEntry("data.bin", contents, 4)
            ],
            TotalSize = contents.Length
        };
        var storage = new RecordingCloudStorageService(contents[..^1]);
        var service = new DownloadService(storage);
        var completed = false;
        Exception? failed = null;
        service.DownloadCompleted += (_, _) => completed = true;
        service.DownloadFailed += (_, ex) => failed = ex;

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.False(completed);
        Assert.IsType<InvalidDataException>(failed);
        Assert.False(File.Exists(Path.Combine(_installPath, "data.bin")));
    }

    [Fact]
    public async Task StartDownloadAsyncDownloadsSmallFilesConcurrently()
    {
        Directory.CreateDirectory(_installPath);
        var files = Enumerable.Range(0, 8)
            .Select(index => new FileEntry
            {
                Path = $"small-{index}.bin",
                Hash = "unused",
                Size = 1
            })
            .ToList();
        var manifest = new GameManifest
        {
            Version = "new",
            Files = files,
            TotalSize = files.Sum(file => file.Size)
        };
        var storage = new ConcurrentFileCloudStorageService(files.Count);
        var service = new DownloadService(storage);
        Exception? failure = null;
        service.DownloadFailed += (_, error) => failure = error;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        await service.StartDownloadAsync(manifest, _installPath, timeout.Token);

        Assert.True(storage.AllDownloadsStarted, "Expected every file transfer to start before any could finish.");
        Assert.Null(failure);
        Assert.All(files, file => Assert.True(File.Exists(Path.Combine(_installPath, file.Path))));
    }

    [Fact]
    public async Task StartDownloadAsyncFallsBackToFullFileWhenChunkDownloadKeepsFailing()
    {
        Directory.CreateDirectory(_installPath);
        var contents = Encoding.ASCII.GetBytes("aaaabbbbccccdddd");
        var manifest = new GameManifest
        {
            Version = "new",
            Files =
            [
                CreateChunkedFileEntry("data.bin", contents, 4)
            ],
            TotalSize = contents.Length
        };
        var storage = new ChunkFailingCloudStorageService(contents, failingChunkOffset: 8);
        var service = new DownloadService(storage);
        var progressEvents = new List<DownloadProgress>();
        var progressSync = new object();
        service.ProgressChanged += (_, progress) =>
        {
            lock (progressSync)
            {
                progressEvents.Add(progress);
            }
        };
        var completed = false;
        Exception? failed = null;
        service.DownloadCompleted += (_, _) => completed = true;
        service.DownloadFailed += (_, ex) => failed = ex;

        await service.StartDownloadAsync(manifest, _installPath, CancellationToken.None);

        Assert.True(completed);
        Assert.Null(failed);
        Assert.True(storage.DownloadFileCalled);
        Assert.Equal(contents, await File.ReadAllBytesAsync(Path.Combine(_installPath, "data.bin")));
        // The fallback re-download must end at exactly the total: the failed chunk attempt's
        // bytes must not be double counted.
        Assert.Equal(contents.Length, progressEvents.Last().BytesDownloaded);
    }

    [Fact]
    public async Task StartDownloadAsyncKeepsProgressMonotonicWhenPatchFallsBackToFullDownload()
    {
        Directory.CreateDirectory(_installPath);
        var oldContents = Encoding.ASCII.GetBytes("aaaaaaaaaabbbbbbbbbbccccccccccddddddddddeeeeeeeeee");
        var newContents = Encoding.ASCII.GetBytes("aaaaaaaaaaBBBBBBBBBBccccccccccddddddddddeeeeeeeeee");
        var localPath = Path.Combine(_installPath, "data.bin");
        await File.WriteAllBytesAsync(localPath, oldContents);
        var oldManifest = new GameManifest
        {
            Version = "old",
            Files =
            [
                CreateChunkedFileEntry("data.bin", oldContents, 10)
            ],
            TotalSize = oldContents.Length
        };
        await File.WriteAllTextAsync(
            Path.Combine(_installPath, "manifest.json"),
            JsonSerializer.Serialize(oldManifest));
        var remoteFile = CreateChunkedFileEntry("data.bin", newContents, 10);
        remoteFile.Chunks[1].Hash = "hash-unavailable";
        var newManifest = new GameManifest
        {
            Version = "new",
            Files = [remoteFile],
            TotalSize = newContents.Length
        };
        var storage = new ChunkFailingCloudStorageService(newContents, failingChunkOffset: 10);
        var service = new DownloadService(storage);
        var progressEvents = new List<DownloadProgress>();
        var progressSync = new object();
        service.ProgressChanged += (_, progress) =>
        {
            lock (progressSync)
            {
                progressEvents.Add(progress);
            }
        };

        await service.StartDownloadAsync(newManifest, _installPath, CancellationToken.None);

        Assert.True(storage.DownloadFileCalled);
        Assert.Equal(newContents, await File.ReadAllBytesAsync(localPath));
        List<DownloadProgress> snapshot;
        lock (progressSync)
        {
            snapshot = [.. progressEvents];
        }

        var percentages = snapshot
            .Where(progress => progress.TotalBytes > 0)
            .Select(progress => progress.ProgressPercentage)
            .ToArray();
        for (var i = 1; i < percentages.Length; i++)
        {
            Assert.True(
                percentages[i] + 0.001 >= percentages[i - 1],
                $"Progress regressed from {percentages[i - 1]:0.###}% to {percentages[i]:0.###}%.");
        }
    }

    [Fact]
    public async Task CheckForUpdatesAsyncRethrowsCancellation()
    {
        var service = new GameService(
            new CancellingCloudStorageService(),
            new FakeDownloadService(),
            new FakeSettingsRepository(_installPath),
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.CheckForUpdatesAsync(CancellationToken.None));

        Assert.NotEqual(GameState.Error, service.GameInfo.State);
    }

    public void Dispose()
    {
        if (Directory.Exists(_installPath))
        {
            Directory.Delete(_installPath, true);
        }
    }

    private class FakeCloudStorageService : ICloudStorageService
    {
        public virtual Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult<GameManifest?>(null);
        }

        public virtual Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<string?>(null);
        }

        public virtual Task<string?> DownloadChunkAsync(
            string remotePath,
            string localPath,
            long offset,
            long length,
            CancellationToken cancellationToken = default,
            IProgress<long>? progress = null)
        {
            return Task.FromResult<string?>(null);
        }

        public Task<bool> FileExistsAsync(string remotePath, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(false);
        }

        public Task<string> GetFileHashAsync(string remotePath, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(string.Empty);
        }
    }

    private sealed class DrainingStorage : FakeCloudStorageService
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;

        public override async Task<string?> DownloadFileAsync(string remotePath, string localPath,
            IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            Started.TrySetResult();
            await Release.Task;
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    private sealed class CancellingCloudStorageService : FakeCloudStorageService
    {
        public override Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
        {
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private sealed class RecordingCloudStorageService : FakeCloudStorageService
    {
        private readonly byte[] _fileContents;
        private bool _progressWasReported;

        public RecordingCloudStorageService(byte[] fileContents)
        {
            _fileContents = fileContents;
        }

        public bool ProgressWasReportedBeforeDownload { get; private set; }
        public bool DownloadFileCalled { get; private set; }
        public string LastDownloadPath { get; private set; } = string.Empty;

        public void MarkProgressReported()
        {
            _progressWasReported = true;
        }

        public override async Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            DownloadFileCalled = true;
            LastDownloadPath = localPath;
            ProgressWasReportedBeforeDownload = _progressWasReported;
            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            await File.WriteAllBytesAsync(localPath, _fileContents, cancellationToken);
            return null;
        }
    }

    private sealed class TransformedFullResponseCloudStorageService : FakeCloudStorageService
    {
        private readonly byte[] _transformedContents;
        private readonly byte[] _expectedContents;

        public TransformedFullResponseCloudStorageService(
            byte[] transformedContents,
            byte[] expectedContents)
        {
            _transformedContents = transformedContents;
            _expectedContents = expectedContents;
        }

        public int FullDownloadCount { get; private set; }
        public List<(long Offset, long Length)> DownloadedRanges { get; } = [];

        public override async Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            FullDownloadCount++;
            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            await File.WriteAllBytesAsync(localPath, _transformedContents, cancellationToken);
            return null;
        }

        public override async Task<string?> DownloadChunkAsync(
            string remotePath,
            string localPath,
            long offset,
            long length,
            CancellationToken cancellationToken = default,
            IProgress<long>? progress = null)
        {
            DownloadedRanges.Add((offset, length));
            Assert.Equal(0, offset);
            Assert.Equal(_expectedContents.LongLength, length);

            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            await File.WriteAllBytesAsync(localPath, _expectedContents, cancellationToken);
            progress?.Report(length);
            return null;
        }
    }

    private sealed class ResumingCloudStorageService : FakeCloudStorageService
    {
        private readonly byte[] _fileContents;

        public ResumingCloudStorageService(byte[] fileContents)
        {
            _fileContents = fileContents;
        }

        public long ExistingLengthAtDownload { get; private set; }

        public override async Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            ExistingLengthAtDownload = File.Exists(localPath)
                ? new FileInfo(localPath).Length
                : 0;
            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            await using var stream = new FileStream(
                localPath,
                FileMode.OpenOrCreate,
                FileAccess.Write,
                FileShare.None);
            stream.Seek(ExistingLengthAtDownload, SeekOrigin.Begin);
            await stream.WriteAsync(
                _fileContents.AsMemory((int)ExistingLengthAtDownload),
                cancellationToken);
            progress?.Report(new DownloadProgress
            {
                FileName = Path.GetFileName(remotePath),
                BytesDownloaded = _fileContents.Length,
                TotalBytes = _fileContents.Length
            });
            return null;
        }
    }

    private sealed class ConcurrentFileCloudStorageService(int expectedDownloads) : FakeCloudStorageService
    {
        private readonly TaskCompletionSource _allStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _startedDownloads;

        public bool AllDownloadsStarted => _allStarted.Task.IsCompletedSuccessfully;

        public override async Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _startedDownloads) == expectedDownloads)
                _allStarted.TrySetResult();

            await _allStarted.Task.WaitAsync(cancellationToken);
            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            await File.WriteAllBytesAsync(localPath, [0], cancellationToken);
            progress?.Report(new DownloadProgress
            {
                FileName = Path.GetFileName(remotePath),
                BytesDownloaded = 1,
                TotalBytes = 1
            });
            return null;
        }
    }

    private sealed class ChunkRecordingCloudStorageService : FakeCloudStorageService
    {
        private readonly byte[] _remoteContents;

        public ChunkRecordingCloudStorageService(byte[] remoteContents)
        {
            _remoteContents = remoteContents;
        }

        public bool DownloadFileCalled { get; private set; }
        public List<DownloadedChunk> DownloadedChunks { get; } = [];

        public override Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            DownloadFileCalled = true;
            throw new InvalidOperationException("Full file download should not be used for chunked delta updates.");
        }

        public override async Task<string?> DownloadChunkAsync(
            string remotePath,
            string localPath,
            long offset,
            long length,
            CancellationToken cancellationToken = default,
            IProgress<long>? progress = null)
        {
            DownloadedChunks.Add(new DownloadedChunk(remotePath, localPath, offset, length));
            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            await using var stream = new FileStream(localPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            stream.Seek(offset, SeekOrigin.Begin);
            await stream.WriteAsync(
                _remoteContents.AsMemory((int)offset, (int)length),
                cancellationToken);
            progress?.Report(length);
            return null;
        }
    }

    private sealed class BlockingChunkCloudStorageService : FakeCloudStorageService
    {
        private readonly int _startedTransferThreshold;
        private readonly TaskCompletionSource _startedTransfers = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _startedTransfersCount;

        public BlockingChunkCloudStorageService(int startedTransferThreshold)
        {
            _startedTransferThreshold = startedTransferThreshold;
        }

        public async Task WaitForStartedTransfersAsync(TimeSpan timeout)
        {
            await _startedTransfers.Task.WaitAsync(timeout);
        }

        public override async Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _startedTransfersCount) >= _startedTransferThreshold)
                _startedTransfers.TrySetResult();

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return null;
        }

        public override async Task<string?> DownloadChunkAsync(
            string remotePath,
            string localPath,
            long offset,
            long length,
            CancellationToken cancellationToken = default,
            IProgress<long>? progress = null)
        {
            if (Interlocked.Increment(ref _startedTransfersCount) >= _startedTransferThreshold)
                _startedTransfers.TrySetResult();

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return null;
        }
    }

    private sealed class ParallelChunkRecordingCloudStorageService : FakeCloudStorageService
    {
        private readonly byte[] _remoteContents;
        private int _activeChunks;

        public ParallelChunkRecordingCloudStorageService(byte[] remoteContents)
        {
            _remoteContents = remoteContents;
        }

        public bool DownloadFileCalled { get; private set; }
        public int MaxConcurrentChunks { get; private set; }

        public override async Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            DownloadFileCalled = true;
            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            await File.WriteAllBytesAsync(localPath, _remoteContents, cancellationToken);
            progress?.Report(new DownloadProgress
            {
                FileName = Path.GetFileName(remotePath),
                BytesDownloaded = _remoteContents.Length,
                TotalBytes = _remoteContents.Length
            });
            return null;
        }

        public override async Task<string?> DownloadChunkAsync(
            string remotePath,
            string localPath,
            long offset,
            long length,
            CancellationToken cancellationToken = default,
            IProgress<long>? progress = null)
        {
            var active = Interlocked.Increment(ref _activeChunks);
            MaxConcurrentChunks = Math.Max(MaxConcurrentChunks, active);
            try
            {
                await Task.Delay(25, cancellationToken);

                var directory = Path.GetDirectoryName(localPath);
                if (!string.IsNullOrWhiteSpace(directory))
                    Directory.CreateDirectory(directory);

                await using var stream = new FileStream(localPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
                stream.Seek(offset, SeekOrigin.Begin);
                await stream.WriteAsync(
                    _remoteContents.AsMemory((int)offset, (int)length),
                    cancellationToken);
                progress?.Report(length);
                return null;
            }
            finally
            {
                Interlocked.Decrement(ref _activeChunks);
            }
        }
    }

    private sealed class ChunkFailingCloudStorageService : FakeCloudStorageService
    {
        private readonly byte[] _remoteContents;
        private readonly long _failingChunkOffset;

        public ChunkFailingCloudStorageService(byte[] remoteContents, long failingChunkOffset)
        {
            _remoteContents = remoteContents;
            _failingChunkOffset = failingChunkOffset;
        }

        public bool DownloadFileCalled { get; private set; }

        public override async Task<string?> DownloadChunkAsync(
            string remotePath,
            string localPath,
            long offset,
            long length,
            CancellationToken cancellationToken = default,
            IProgress<long>? progress = null)
        {
            if (offset == _failingChunkOffset)
                throw new InvalidOperationException("Chunk source is permanently broken.");

            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            await using var stream = new FileStream(localPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
            stream.Seek(offset, SeekOrigin.Begin);
            await stream.WriteAsync(_remoteContents.AsMemory((int)offset, (int)length), cancellationToken);
            progress?.Report(length);
            return null;
        }

        public override async Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            DownloadFileCalled = true;
            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            await File.WriteAllBytesAsync(localPath, _remoteContents, cancellationToken);
            progress?.Report(new DownloadProgress
            {
                FileName = Path.GetFileName(remotePath),
                BytesDownloaded = _remoteContents.Length,
                TotalBytes = _remoteContents.Length
            });
            return Convert.ToHexString(SHA256.HashData(_remoteContents)).ToLowerInvariant();
        }
    }

    private sealed class SlowTailChunkCloudStorageService : FakeCloudStorageService
    {
        private readonly byte[] _remoteContents;

        public SlowTailChunkCloudStorageService(byte[] remoteContents)
        {
            _remoteContents = remoteContents;
        }

        public override async Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            await File.WriteAllBytesAsync(localPath, _remoteContents, cancellationToken);
            progress?.Report(new DownloadProgress
            {
                FileName = Path.GetFileName(remotePath),
                BytesDownloaded = _remoteContents.Length - 1,
                TotalBytes = _remoteContents.Length
            });
            await Task.Delay(600, cancellationToken);
            progress?.Report(new DownloadProgress
            {
                FileName = Path.GetFileName(remotePath),
                BytesDownloaded = _remoteContents.Length,
                TotalBytes = _remoteContents.Length
            });
            return null;
        }

        public override async Task<string?> DownloadChunkAsync(
            string remotePath,
            string localPath,
            long offset,
            long length,
            CancellationToken cancellationToken = default,
            IProgress<long>? progress = null)
        {
            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            await using var stream = new FileStream(localPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
            stream.Seek(offset, SeekOrigin.Begin);
            await stream.WriteAsync(
                _remoteContents.AsMemory((int)offset, (int)length),
                cancellationToken);

            progress?.Report(length - 1);
            await Task.Delay(600, cancellationToken);
            progress?.Report(length);
            return null;
        }
    }

    private sealed class FakeDownloadService : IDownloadService
    {
        public bool IsDownloading => false;
        public DownloadProgress? CurrentProgress => null;
        public event EventHandler<DownloadProgress>? ProgressChanged
        {
            add { }
            remove { }
        }
        public event EventHandler<string>? DownloadCompleted
        {
            add { }
            remove { }
        }
        public event EventHandler<Exception>? DownloadFailed
        {
            add { }
            remove { }
        }

        public Task StartDownloadAsync(
            GameManifest manifest,
            string destinationPath,
            CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        public Task PauseDownloadAsync() => Task.CompletedTask;
        public Task ResumeDownloadAsync() => Task.CompletedTask;
        public Task CancelDownloadAsync() => Task.CompletedTask;
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        private readonly LauncherSettings _settings;

        public FakeSettingsRepository(string installPath, int parallelDownloads = 4)
        {
            _settings = new LauncherSettings
            {
                InstallPath = installPath,
                GameUpdatesEnabled = true,
                ParallelDownloads = parallelDownloads
            };
        }

        public Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(_settings);
        }

        public Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class FakeGameforgeLauncherEmulatorFactory : IGameforgeLauncherEmulatorFactory
    {
        public IGameforgeLauncherEmulator Create(
            string accountName,
            string token,
            string installPath,
            string? gameExecutable = null,
            string? lifetimePipeName = null)
        {
            throw new UnreachableException();
        }
    }

    private sealed class FakeGameClientLifetimeMonitor : IGameClientLifetimeMonitor
    {
        public string CreatePipeName(string? accountId) => "unused";
        public IGameClientLifetimeLease Watch(string pipeName, Action<string> onClosed) => throw new UnreachableException();
    }

    private sealed class FakeGameClientLifetimeLease : IGameClientLifetimeLease
    {
        public string PipeName => "unused";
        public void Dispose()
        {
        }
    }

    private sealed record DownloadedChunk(string RemotePath, string LocalPath, long Offset, long Length);

    private static FileEntry CreateChunkedFileEntry(string path, byte[] contents, int chunkSize)
    {
        var chunks = new List<ChunkInfo>();
        for (var offset = 0; offset < contents.Length; offset += chunkSize)
        {
            var size = Math.Min(chunkSize, contents.Length - offset);
            chunks.Add(new ChunkInfo
            {
                Index = chunks.Count,
                Offset = offset,
                Size = size,
                Hash = Sha256Hex(contents.AsSpan(offset, size).ToArray())
            });
        }

        return new FileEntry
        {
            Path = path,
            Hash = Sha256Hex(contents),
            Size = contents.Length,
            Chunks = chunks
        };
    }

    private static string Sha256Hex(byte[] bytes)
    {
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

}
