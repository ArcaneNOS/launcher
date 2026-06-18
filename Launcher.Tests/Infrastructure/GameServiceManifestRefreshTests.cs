using System.Diagnostics;
using Launcher.Application.Abstractions;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;
using Launcher.Domain.Manifests;
using Launcher.Domain.Settings;
using Launcher.Infrastructure.Game;
using Launcher.Infrastructure.Gameforge;

namespace Launcher.Tests.Infrastructure;

public sealed class GameServiceManifestRefreshTests : IDisposable
{
    private readonly string _installPath = Path.Combine(
        Path.GetTempPath(),
        "ArcaneGameServiceManifestRefreshTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task RepairGameRefreshesRemoteManifestBeforeDownload()
    {
        var staleManifest = CreateManifest("2026.06.18.bad", "NSgtdData.NOS");
        var freshManifest = CreateManifest("2026.06.18.good", "NostaleData/NSgtdData.NOS");
        var cloudStorage = new SequencedCloudStorageService(staleManifest, freshManifest);
        var downloadService = new CapturingDownloadService();
        var service = new GameService(
            cloudStorage,
            downloadService,
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            new ThrowingGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());

        await service.CheckForUpdatesAsync(CancellationToken.None);
        await service.RepairGameAsync(null, CancellationToken.None);

        Assert.Equal(2, cloudStorage.GetManifestCalls);
        var downloadedFile = Assert.Single(downloadService.Manifest?.Files ?? []);
        Assert.Equal("NostaleData/NSgtdData.NOS", downloadedFile.Path);
        Assert.Equal("2026.06.18.good", service.GameInfo.LatestVersion);
    }

    public void Dispose()
    {
        if (Directory.Exists(_installPath))
            Directory.Delete(_installPath, true);
    }

    private static GameManifest CreateManifest(string version, string path)
    {
        return new GameManifest
        {
            Version = version,
            TotalSize = 1,
            Files =
            [
                new FileEntry
                {
                    Path = path,
                    Hash = new string('a', 64),
                    Size = 1
                }
            ]
        };
    }

    private sealed class SequencedCloudStorageService : ICloudStorageService
    {
        private readonly Queue<GameManifest> _manifests;

        public SequencedCloudStorageService(params GameManifest[] manifests)
        {
            _manifests = new Queue<GameManifest>(manifests);
        }

        public int GetManifestCalls { get; private set; }

        public Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
        {
            GetManifestCalls++;
            return Task.FromResult<GameManifest?>(_manifests.Count > 1 ? _manifests.Dequeue() : _manifests.Peek());
        }

        public Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            throw new UnreachableException();
        }

        public Task DownloadChunkAsync(
            string remotePath,
            string localPath,
            long offset,
            long length,
            CancellationToken cancellationToken = default,
            IProgress<long>? progress = null)
        {
            throw new UnreachableException();
        }

        public Task<bool> FileExistsAsync(string remotePath, CancellationToken cancellationToken = default)
        {
            throw new UnreachableException();
        }

        public Task<string> GetFileHashAsync(string remotePath, CancellationToken cancellationToken = default)
        {
            throw new UnreachableException();
        }
    }

    private sealed class CapturingDownloadService : IDownloadService
    {
        public GameManifest? Manifest { get; private set; }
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
            Manifest = manifest;
            return Task.CompletedTask;
        }

        public Task PauseDownloadAsync() => Task.CompletedTask;
        public Task ResumeDownloadAsync() => Task.CompletedTask;
        public Task CancelDownloadAsync() => Task.CompletedTask;
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        private readonly LauncherSettings _settings;

        public FakeSettingsRepository(LauncherSettings settings)
        {
            _settings = settings;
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

    private sealed class ThrowingGameforgeLauncherEmulatorFactory : IGameforgeLauncherEmulatorFactory
    {
        public IGameforgeLauncherEmulator Create(
            string accountName,
            string token,
            string installPath,
            int gameLanguage = 0,
            string? gameExecutable = null,
            string? lifetimePipeName = null)
        {
            throw new UnreachableException();
        }
    }

    private sealed class FakeGameClientLifetimeMonitor : IGameClientLifetimeMonitor
    {
        public string CreatePipeName(string? accountId) => "test-pipe";

        public IGameClientLifetimeLease Watch(string pipeName, Action<string> onClosed)
        {
            throw new UnreachableException();
        }
    }
}
