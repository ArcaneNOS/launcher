using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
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
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());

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
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());

        var ex = await Assert.ThrowsAsync<FileNotFoundException>(
            () => service.LaunchGameAsync("token", "account"));

        Assert.Equal(Path.Combine(_installPath, "localhost.exe"), ex.FileName);
    }

    [Fact]
    public async Task CheckForUpdatesMarksUpdateAvailableWhenCurrentVersionFileIsMissing()
    {
        Directory.CreateDirectory(_installPath);
        var manifest = new GameManifest
        {
            Version = "1.0.0",
            Files =
            [
                new FileEntry
                {
                    Path = "data/missing.bin",
                    Hash = "f2ca1bb6c7e907d06dafe4687e579fce75b125df5c76ed69839225b14d75cbc5",
                    Size = 4
                }
            ]
        };
        await File.WriteAllTextAsync(
            Path.Combine(_installPath, "manifest.json"),
            JsonSerializer.Serialize(manifest));

        var service = new GameService(
            new ReturningCloudStorageService(manifest),
            new FakeDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());

        var updateAvailable = await service.CheckForUpdatesAsync(CancellationToken.None);

        Assert.True(updateAvailable);
        Assert.Equal(GameState.UpdateAvailable, service.GameInfo.State);
    }

    [Fact]
    public async Task CheckForUpdatesMarksUpdateAvailableWhenCriticalFileHashDoesNotMatchCurrentManifest()
    {
        Directory.CreateDirectory(_installPath);
        var expectedContents = "current!"u8.ToArray();
        await File.WriteAllBytesAsync(Path.Combine(_installPath, "Arcane.exe"), "stale!!!"u8.ToArray());
        var manifest = new GameManifest
        {
            Version = "1.0.0",
            Files =
            [
                new FileEntry
                {
                    Path = "Arcane.exe",
                    Hash = Convert.ToHexString(SHA256.HashData(expectedContents)).ToLowerInvariant(),
                    Size = expectedContents.Length
                }
            ]
        };
        await File.WriteAllTextAsync(
            Path.Combine(_installPath, "manifest.json"),
            JsonSerializer.Serialize(manifest));
        var service = new GameService(
            new ReturningCloudStorageService(manifest),
            new FakeDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());

        var updateAvailable = await service.CheckForUpdatesAsync(CancellationToken.None);

        Assert.True(updateAvailable);
        Assert.Equal(GameState.UpdateAvailable, service.GameInfo.State);
        Assert.False(File.Exists(Path.Combine(_installPath, "Arcane.exe")));
    }

    [Fact]
    public async Task CheckForUpdatesStoresManifestFetchFailureForDiagnostics()
    {
        var service = new GameService(
            new FailingManifestCloudStorageService(new HttpRequestException("CDN 404 at https://cdn.arcanegn.com/manifest.json")),
            new FakeDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());

        var updateAvailable = await service.CheckForUpdatesAsync(CancellationToken.None);

        Assert.False(updateAvailable);
        Assert.Equal(GameState.Error, service.GameInfo.State);
        Assert.Contains("Update check failed", service.GameInfo.LastErrorMessage);
        Assert.Contains("CDN 404", service.GameInfo.LastErrorMessage);
    }

    [Fact]
    public async Task InstallGameStoresDownloadFailureForDiagnostics()
    {
        var manifest = new GameManifest
        {
            Version = "1.0.0",
            Files =
            [
                new FileEntry
                {
                    Path = "data/missing.bin",
                    Hash = "f2ca1bb6c7e907d06dafe4687e579fce75b125df5c76ed69839225b14d75cbc5",
                    Size = 4
                }
            ]
        };
        var service = new GameService(
            new ReturningCloudStorageService(manifest),
            new FailingDownloadService(new HttpRequestException("CDN 403 at https://cdn.arcanegn.com/client/data/missing.bin")),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());

        await service.InstallGameAsync(null, CancellationToken.None);

        Assert.Equal(GameState.Error, service.GameInfo.State);
        Assert.Contains("Download failed", service.GameInfo.LastErrorMessage);
        Assert.Contains("CDN 403", service.GameInfo.LastErrorMessage);
    }

    [Fact]
    public async Task InstallGamePublishesDownloadingStateBeforeWaitingForManifest()
    {
        var manifest = new GameManifest
        {
            Version = "1.0.0",
            Files =
            [
                new FileEntry
                {
                    Path = "data/game.bin",
                    Hash = "f2ca1bb6c7e907d06dafe4687e579fce75b125df5c76ed69839225b14d75cbc5",
                    Size = 4
                }
            ]
        };
        var cloudStorage = new BlockingManifestCloudStorageService(manifest);
        var downloadService = new CompletingDownloadService();
        var service = new GameService(
            cloudStorage,
            downloadService,
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());
        var observedStates = new List<GameState>();
        service.GameStateChanged += (_, state) => observedStates.Add(state);

        var installTask = service.InstallGameAsync(null, CancellationToken.None);
        await cloudStorage.ManifestRequested.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(GameState.Downloading, service.GameInfo.State);
        Assert.Contains(GameState.Downloading, observedStates);
        Assert.Equal(_installPath, service.GameInfo.InstallPath);
        Assert.False(downloadService.Started);

        cloudStorage.CompleteManifest();
        await installTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(downloadService.Started);
    }

    [Fact]
    public async Task CheckForUpdatesKeepsDownloadStateWhenDownloadIsAlreadyActive()
    {
        var cloudStorage = new ThrowingCloudStorageService();
        var service = new GameService(
            cloudStorage,
            new ActiveDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());
        service.GameInfo.State = GameState.Downloading;
        service.GameInfo.InstallPath = _installPath;
        var observedStates = new List<GameState>();
        service.GameStateChanged += (_, state) => observedStates.Add(state);

        var updateAvailable = await service.CheckForUpdatesAsync(CancellationToken.None);

        Assert.False(updateAvailable);
        Assert.False(cloudStorage.GetManifestCalled);
        Assert.Equal(GameState.Downloading, service.GameInfo.State);
        Assert.DoesNotContain(GameState.NotInstalled, observedStates);
        Assert.DoesNotContain(GameState.UpdateAvailable, observedStates);
        Assert.DoesNotContain(GameState.Ready, observedStates);
    }

    [Fact]
    public async Task CheckForUpdatesDoesNotOverwriteDownloadStateWhenDownloadStartsWhileManifestIsPending()
    {
        var manifest = new GameManifest
        {
            Version = "1.0.0",
            Files =
            [
                new FileEntry
                {
                    Path = "data/game.bin",
                    Hash = "f2ca1bb6c7e907d06dafe4687e579fce75b125df5c76ed69839225b14d75cbc5",
                    Size = 4
                }
            ]
        };
        var cloudStorage = new BlockingManifestCloudStorageService(manifest);
        var service = new GameService(
            cloudStorage,
            new FakeDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());
        var observedStates = new List<GameState>();
        service.GameStateChanged += (_, state) => observedStates.Add(state);

        var updateCheck = service.CheckForUpdatesAsync(CancellationToken.None);
        await cloudStorage.ManifestRequested.WaitAsync(TimeSpan.FromSeconds(5));

        service.GameInfo.State = GameState.Downloading;
        cloudStorage.CompleteManifest();

        var updateAvailable = await updateCheck.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(updateAvailable);
        Assert.Equal(GameState.Downloading, service.GameInfo.State);
        Assert.DoesNotContain(GameState.NotInstalled, observedStates);
        Assert.DoesNotContain(GameState.UpdateAvailable, observedStates);
        Assert.DoesNotContain(GameState.Ready, observedStates);
    }

    [Fact]
    public async Task CheckForUpdatesTrustsCurrentManifestWithoutHashingExistingPayloads()
    {
        Directory.CreateDirectory(_installPath);
        var localPath = Path.Combine(_installPath, "data/current.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, "game");
        var manifest = new GameManifest
        {
            Version = "1.0.0",
            Files =
            [
                new FileEntry
                {
                    Path = "data/current.bin",
                    Hash = "unused-current-manifest-hash",
                    Size = 4
                }
            ]
        };
        await File.WriteAllTextAsync(
            Path.Combine(_installPath, "manifest.json"),
            JsonSerializer.Serialize(manifest));

        await using var lockedFile = new FileStream(localPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var service = new GameService(
            new ReturningCloudStorageService(manifest),
            new FakeDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());

        var updateAvailable = await service.CheckForUpdatesAsync(CancellationToken.None);

        Assert.False(updateAvailable);
        Assert.Equal(GameState.Ready, service.GameInfo.State);
    }

    [Fact]
    public async Task CheckForUpdatesDoesNotMarkExistingConfigDatForUpdate()
    {
        Directory.CreateDirectory(_installPath);
        var localConfig = Path.Combine(_installPath, "Config.dat");
        await File.WriteAllTextAsync(localConfig, "player config");
        var manifest = new GameManifest
        {
            Version = "1.0.0",
            Files =
            [
                new FileEntry
                {
                    Path = "Config.dat",
                    Hash = new string('a', 64),
                    Size = 1024
                }
            ]
        };
        await File.WriteAllTextAsync(
            Path.Combine(_installPath, "manifest.json"),
            JsonSerializer.Serialize(manifest));
        var service = new GameService(
            new ReturningCloudStorageService(manifest),
            new FakeDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());

        var updateAvailable = await service.CheckForUpdatesAsync(CancellationToken.None);

        Assert.False(updateAvailable);
        Assert.Equal(GameState.Ready, service.GameInfo.State);
    }

    [Fact]
    public async Task VerifyIntegrityAcceptsFilesWhenSizeMatchesEvenIfManifestHashDiffers()
    {
        Directory.CreateDirectory(_installPath);
        var localPath = Path.Combine(_installPath, "data/current.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, "game");
        var manifest = new GameManifest
        {
            Version = "1.0.0",
            Files =
            [
                new FileEntry
                {
                    Path = "data/current.bin",
                    Hash = "intentionally-wrong",
                    Size = 4
                }
            ]
        };
        var service = new GameService(
            new ReturningCloudStorageService(manifest),
            new FakeDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());

        var valid = await service.VerifyIntegrityAsync(cancellationToken: CancellationToken.None);

        Assert.True(valid);
        Assert.Empty(service.GameInfo.LastErrorMessage);
    }

    [Fact]
    public async Task VerifyIntegrityAcceptsExistingConfigDatWithoutSizeOrHashValidation()
    {
        Directory.CreateDirectory(_installPath);
        var localConfig = Path.Combine(_installPath, "Config.dat");
        await File.WriteAllTextAsync(localConfig, "player config");
        var manifest = new GameManifest
        {
            Version = "1.0.0",
            Files =
            [
                new FileEntry
                {
                    Path = "Config.dat",
                    Hash = new string('a', 64),
                    Size = 1024
                }
            ]
        };
        var service = new GameService(
            new ReturningCloudStorageService(manifest),
            new FakeDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            new FakeGameforgeLauncherEmulatorFactory(),
            new FakeGameClientLifetimeMonitor());

        var valid = await service.VerifyIntegrityAsync(cancellationToken: CancellationToken.None);

        Assert.True(valid);
        Assert.Empty(service.GameInfo.LastErrorMessage);
        Assert.Equal("player config", await File.ReadAllTextAsync(localConfig));
    }

    [Fact]
    public async Task LaunchUnlocksWhenProcessExitsBeforeLifetimePipeConnects()
    {
        Directory.CreateDirectory(_installPath);
        await File.WriteAllTextAsync(Path.Combine(_installPath, "Arcane.exe"), string.Empty);
        var lifetimeMonitor = new FakeGameClientLifetimeMonitor();
        var service = new GameService(
            new ThrowingCloudStorageService(),
            new FakeDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            new AlreadyExitedGameforgeLauncherEmulatorFactory(),
            lifetimeMonitor);

        await service.LaunchGameAsync("token", "account", "account:1", 1);

        Assert.Equal(GameState.Ready, service.GameInfo.State);
        Assert.Equal(0, service.RunningInstanceCount);
        Assert.False(service.IsAccountRunning("account:1"));
    }

    [Fact]
    public async Task ClientLifetimeCloseDoesNotOverwriteActiveDownloadState()
    {
        Directory.CreateDirectory(_installPath);
        await File.WriteAllTextAsync(Path.Combine(_installPath, "Arcane.exe"), string.Empty);
        using var factory = new RecordingGameforgeLauncherEmulatorFactory();
        var lifetimeMonitor = new FakeGameClientLifetimeMonitor();
        var service = new GameService(
            new ThrowingCloudStorageService(),
            new ActiveDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = true
            }),
            factory,
            lifetimeMonitor);
        var observedStates = new List<GameState>();
        service.GameStateChanged += (_, state) => observedStates.Add(state);

        await service.LaunchGameAsync("token", "account", "account:1", 1);
        service.GameInfo.State = GameState.Downloading;

        lifetimeMonitor.CloseLastPipe();

        Assert.Equal(GameState.Downloading, service.GameInfo.State);
        Assert.DoesNotContain(GameState.Ready, observedStates);
    }

    [Fact]
    public async Task SecondRunningLaunchUsesCanonicalExecutable()
    {
        Directory.CreateDirectory(_installPath);
        var sourceExecutable = Path.Combine(_installPath, "localhost.exe");
        await File.WriteAllTextAsync(sourceExecutable, "game");
        using var factory = new RecordingGameforgeLauncherEmulatorFactory();
        var service = new GameService(
            new ThrowingCloudStorageService(),
            new FakeDownloadService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = _installPath,
                GameUpdatesEnabled = false
            }),
            factory,
            new FakeGameClientLifetimeMonitor());

        await service.LaunchGameAsync("token-a", "Alpha", "account:1", 1);
        await service.LaunchGameAsync("token-b", "Beta", "account:2", 2);

        Assert.Equal(new[] { "localhost.exe", "localhost.exe" }, factory.GameExecutables);
        Assert.False(File.Exists(Path.Combine(_installPath, "localhost.arcane.2.exe")));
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

        public Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            throw new UnreachableException();
        }

        public Task<string?> DownloadChunkAsync(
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

    private sealed class ReturningCloudStorageService : ICloudStorageService
    {
        private readonly GameManifest _manifest;

        public ReturningCloudStorageService(GameManifest manifest)
        {
            _manifest = manifest;
        }

        public Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult<GameManifest?>(_manifest);
        }

        public Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            throw new UnreachableException();
        }

        public Task<string?> DownloadChunkAsync(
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

    private sealed class FailingManifestCloudStorageService : ICloudStorageService
    {
        private readonly Exception _exception;

        public FailingManifestCloudStorageService(Exception exception)
        {
            _exception = exception;
        }

        public Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
        {
            throw _exception;
        }

        public Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            throw new UnreachableException();
        }

        public Task<string?> DownloadChunkAsync(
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

    private sealed class BlockingManifestCloudStorageService : ICloudStorageService
    {
        private readonly GameManifest _manifest;
        private readonly TaskCompletionSource _manifestRequested =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _releaseManifest =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public BlockingManifestCloudStorageService(GameManifest manifest)
        {
            _manifest = manifest;
        }

        public Task ManifestRequested => _manifestRequested.Task;

        public async Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
        {
            _manifestRequested.TrySetResult();
            await _releaseManifest.Task.WaitAsync(cancellationToken);
            return _manifest;
        }

        public void CompleteManifest()
        {
            _releaseManifest.TrySetResult();
        }

        public Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            throw new UnreachableException();
        }

        public Task<string?> DownloadChunkAsync(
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

    private sealed class CompletingDownloadService : IDownloadService
    {
        public bool Started { get; private set; }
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
            Started = true;
            return Task.CompletedTask;
        }

        public Task PauseDownloadAsync() => Task.CompletedTask;
        public Task ResumeDownloadAsync() => Task.CompletedTask;
        public Task CancelDownloadAsync() => Task.CompletedTask;
    }

    private sealed class ActiveDownloadService : IDownloadService
    {
        public bool IsDownloading => true;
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

    private sealed class FailingDownloadService : IDownloadService
    {
        private readonly Exception _exception;

        public FailingDownloadService(Exception exception)
        {
            _exception = exception;
        }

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
        public event EventHandler<Exception>? DownloadFailed;

        public Task StartDownloadAsync(
            GameManifest manifest,
            string destinationPath,
            CancellationToken cancellationToken = default)
        {
            DownloadFailed?.Invoke(this, _exception);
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

    private sealed class AlreadyExitedGameforgeLauncherEmulatorFactory : IGameforgeLauncherEmulatorFactory
    {
        public IGameforgeLauncherEmulator Create(
            string accountName,
            string token,
            string installPath,
            string? gameExecutable = null,
            string? lifetimePipeName = null)
        {
            return new AlreadyExitedGameforgeLauncherEmulator();
        }
    }

    private sealed class AlreadyExitedGameforgeLauncherEmulator : IGameforgeLauncherEmulator
    {
        public event EventHandler<ClientConnectedEventArgs>? ClientConnected
        {
            add { }
            remove { }
        }

        public event EventHandler<JsonRpcRequestEventArgs>? RequestReceived
        {
            add { }
            remove { }
        }

        public event EventHandler<EmulatorErrorEventArgs>? ErrorOccurred
        {
            add { }
            remove { }
        }

        public string SessionId => "test-session";
        public bool IsReady => true;

        public Task<Process?> LaunchAsync(CancellationToken cancellationToken = default)
        {
            var started = Process.Start(new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe",
                Arguments = "/c exit 0",
                CreateNoWindow = true,
                UseShellExecute = false
            });

            started?.WaitForExit();
            return Task.FromResult(started);
        }

        public void Dispose()
        {
        }
    }

    private sealed class RecordingGameforgeLauncherEmulatorFactory : IGameforgeLauncherEmulatorFactory, IDisposable
    {
        private readonly List<RecordingGameforgeLauncherEmulator> _emulators = new();

        public List<string?> GameExecutables { get; } = new();

        public IGameforgeLauncherEmulator Create(
            string accountName,
            string token,
            string installPath,
            string? gameExecutable = null,
            string? lifetimePipeName = null)
        {
            GameExecutables.Add(gameExecutable);
            var emulator = new RecordingGameforgeLauncherEmulator();
            _emulators.Add(emulator);
            return emulator;
        }

        public void Dispose()
        {
            foreach (var emulator in _emulators)
                emulator.Dispose();
        }
    }

    private sealed class RecordingGameforgeLauncherEmulator : IGameforgeLauncherEmulator
    {
        private Process? _process;

        public event EventHandler<ClientConnectedEventArgs>? ClientConnected
        {
            add { }
            remove { }
        }

        public event EventHandler<JsonRpcRequestEventArgs>? RequestReceived
        {
            add { }
            remove { }
        }

        public event EventHandler<EmulatorErrorEventArgs>? ErrorOccurred
        {
            add { }
            remove { }
        }

        public string SessionId => "test-session";
        public bool IsReady => true;

        public Task<Process?> LaunchAsync(CancellationToken cancellationToken = default)
        {
            _process = Process.Start(new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe",
                Arguments = "/c ping -n 30 127.0.0.1 > nul",
                CreateNoWindow = true,
                UseShellExecute = false
            });

            return Task.FromResult(_process);
        }

        public void Dispose()
        {
            try
            {
                if (_process is { HasExited: false })
                    _process.Kill(true);
            }
            catch
            {
            }

            _process?.Dispose();
        }
    }

    private sealed class FakeGameClientLifetimeMonitor : IGameClientLifetimeMonitor
    {
        private int _nextId;
        private readonly Dictionary<string, FakeGameClientLifetimeLease> _leases = new(StringComparer.Ordinal);

        public string? LastPipeName { get; private set; }

        public string CreatePipeName(string? accountId)
        {
            LastPipeName = $"arcane-test-pipe-{Interlocked.Increment(ref _nextId)}";
            return LastPipeName;
        }

        public IGameClientLifetimeLease Watch(string pipeName, Action<string> onClosed)
        {
            var lease = new FakeGameClientLifetimeLease(pipeName, onClosed);
            _leases[pipeName] = lease;
            return lease;
        }

        public void CloseLastPipe()
        {
            Assert.NotNull(LastPipeName);
            Assert.True(_leases.TryGetValue(LastPipeName!, out var lease));
            lease.Close();
        }
    }

    private sealed class FakeGameClientLifetimeLease : IGameClientLifetimeLease
    {
        private readonly Action<string> _onClosed;
        private bool _closed;

        public FakeGameClientLifetimeLease(string pipeName, Action<string> onClosed)
        {
            PipeName = pipeName;
            _onClosed = onClosed;
        }

        public string PipeName { get; }

        public void Close()
        {
            if (_closed)
                return;

            _closed = true;
            _onClosed(PipeName);
        }

        public void Dispose()
        {
        }
    }
}
