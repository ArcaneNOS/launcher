using System.Diagnostics;
using Launcher.Application.Abstractions;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;
using Launcher.Domain.Manifests;
using Launcher.Domain.Settings;
using Launcher.Infrastructure.Game;
using Launcher.Infrastructure.Gameforge;

namespace Launcher.Tests.Infrastructure;

public sealed class GameServiceUpdateModeTests : IDisposable
{
    private readonly string _installPath = Path.Combine(
        Path.GetTempPath(),
        "ArcaneGameServiceUpdateModeTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CheckForUpdatesMarksGameReadyWithoutCallingStorageWhenGameUpdatesAreDisabled()
    {
        var cloudStorage = new ThrowingCloudStorageService();
        var service = new GameService(
            cloudStorage,
            new FakeDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = false
            }),
            new FakeGameforgeLauncherEmulatorFactory());

        var updateAvailable = await service.CheckForUpdatesAsync(CancellationToken.None);

        Assert.False(updateAvailable);
        Assert.False(cloudStorage.GetManifestCalled);
        Assert.Equal(GameState.Ready, service.GameInfo.State);
        Assert.Equal(_installPath, service.GameInfo.InstallPath);
    }

    [Fact]
    public async Task LaunchUsesLocalhostExecutableWhenGameUpdatesAreDisabled()
    {
        var service = new GameService(
            new ThrowingCloudStorageService(),
            new FakeDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = false
            }),
            new FakeGameforgeLauncherEmulatorFactory());

        var ex = await Assert.ThrowsAsync<FileNotFoundException>(
            () => service.LaunchGameAsync("token", "account"));

        Assert.Equal(Path.Combine(_installPath, "localhost.exe"), ex.FileName);
    }

    public void Dispose()
    {
        if (Directory.Exists(_installPath))
            Directory.Delete(_installPath, true);
    }

    private sealed class ThrowingCloudStorageService : ICloudStorageService
    {
        public bool GetManifestCalled { get; private set; }

        public Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
        {
            GetManifestCalled = true;
            throw new UnreachableException("Update-disabled mode must not fetch the remote manifest.");
        }

        public Task DownloadFileAsync(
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
            CancellationToken cancellationToken = default)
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
            throw new UnreachableException();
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

    private sealed class FakeGameforgeLauncherEmulatorFactory : IGameforgeLauncherEmulatorFactory
    {
        public IGameforgeLauncherEmulator Create(
            string accountName,
            string token,
            string installPath,
            int gameLanguage = 0,
            string? gameExecutable = null)
        {
            throw new UnreachableException();
        }
    }
}
