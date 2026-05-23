using System.Diagnostics;
using Launcher.Application.Abstractions;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;
using Launcher.Domain.Manifests;
using Launcher.Domain.Settings;
using Launcher.Infrastructure.Downloads;
using Launcher.Infrastructure.Game;
using Launcher.Infrastructure.Gameforge;

namespace Launcher.Tests.Infrastructure;

public sealed class DownloadServiceTests : IDisposable
{
    private readonly string _installPath = Path.Combine(Path.GetTempPath(), "ArcaneDownloadTests", Guid.NewGuid().ToString("N"));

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

        public virtual Task DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        public Task DownloadChunkAsync(
            string remotePath,
            string localPath,
            long offset,
            long length,
            CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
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

    private sealed class CancellingCloudStorageService : FakeCloudStorageService
    {
        public override Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
        {
            throw new OperationCanceledException(cancellationToken);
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

        public FakeSettingsRepository(string installPath)
        {
            _settings = new LauncherSettings
            {
                InstallPath = installPath,
                GameUpdatesEnabled = true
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
            int gameLanguage = 0,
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
}
