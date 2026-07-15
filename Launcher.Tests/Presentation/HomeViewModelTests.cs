using System.Globalization;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Application.Common;
using Launcher.Application.Game;
using Launcher.Domain.Accounts;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;
using Launcher.Domain.Manifests;
using Launcher.Domain.News;
using Launcher.Domain.Settings;
using Launcher.Infrastructure.Downloads;
using Launcher.Infrastructure.Game;
using Launcher.Infrastructure.Gameforge;
using Launcher.Presentation.Abstractions;
using Launcher.Presentation.ViewModels;

namespace Launcher.Tests.Presentation;

public sealed class HomeViewModelTests
{
    [Fact]
    public async Task PlayUsesFreshSettingsWhenEnsuringInstallPath()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = string.Empty,
            LastUsername = "old-user",
            CachedGameState = GameState.NotInstalled
        });
        var gameService = new FakeGameService(GameState.NotInstalled);
        var playGameUseCase = new FakePlayGameUseCase(gameService.GameInfo);
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            playGameUseCase,
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        await viewModel.InitializeAsync();
        settings.Replace(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            LastUsername = "new-user",
            CachedGameState = GameState.NotInstalled
        });

        await viewModel.PlayCommand.ExecuteAsync(null);

        Assert.True(playGameUseCase.ExecuteCalled);
        Assert.Equal(@"D:\Arcane", settings.Current.InstallPath);
        Assert.Equal("new-user", settings.Current.LastUsername);
    }

    [Fact]
    public async Task InitializeDoesNotRunAutomaticIntegritySweepForReadyInstall()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Ready
        });
        var gameService = new FakeGameService(GameState.Ready);
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));
        viewModel.ApplyAuthenticatedSession("token", "Erwann", "account:1", 1);

        await viewModel.InitializeAsync();

        Assert.False(viewModel.IsIntegrityChecking);
        Assert.True(viewModel.CanPlay);
        Assert.True(viewModel.CanUseSecondAccount);
        Assert.False(gameService.VerifyIntegrityCalled);
        Assert.False(gameService.RepairCalled);
        Assert.Equal(0, settings.Current.VerifiedIntegrityGeneration);
    }

    [Fact]
    public async Task InitializeDoesNotBlockPlayOnAutomaticIntegritySweep()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Ready
        });
        var gameService = new FakeGameService(GameState.Ready);
        var playGameUseCase = new FakePlayGameUseCase(gameService.GameInfo);
        var initializeHomeUseCase = new BlockingInitializeHomeUseCase(gameService.GameInfo);
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            playGameUseCase,
            new FakeCreateLinkedAccountUseCase(),
            initializeHomeUseCase);
        viewModel.ApplyAuthenticatedSession("token", "Erwann", "account:1", 1);

        var initialize = viewModel.InitializeAsync();
        await initializeHomeUseCase.Started.Task;

        Assert.True(viewModel.IsHomeReady);
        Assert.False(viewModel.IsIntegrityChecking);
        Assert.True(viewModel.CanPlay);

        await viewModel.PlayCommand.ExecuteAsync(null);

        Assert.True(playGameUseCase.ExecuteCalled);

        initializeHomeUseCase.Complete();
        await initialize;

        Assert.False(gameService.VerifyIntegrityCalled);
        Assert.False(viewModel.IsIntegrityChecking);
        Assert.True(viewModel.CanPlay);
    }

    [Fact]
    public async Task InitializeKeepsLiveDownloadStateWhileStartupCheckIsPending()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.NotInstalled
        });
        var gameService = new FakeGameService(GameState.Downloading);
        var initializeHomeUseCase = new BlockingInitializeHomeUseCase(gameService.GameInfo);
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            initializeHomeUseCase);

        var initialize = viewModel.InitializeAsync();
        await initializeHomeUseCase.Started.Task;

        Assert.True(viewModel.IsHomeReady);
        Assert.Equal(GameState.Downloading, viewModel.GameInfo.State);
        Assert.Equal("Downloading", viewModel.PlayButtonText);
        Assert.False(viewModel.CanPlay);
        Assert.True(viewModel.ShowDownloadProgress);

        initializeHomeUseCase.Complete();
        await initialize;
    }

    [Fact]
    public async Task InitializeClearsPendingIntegrityBlockWhenInitializationFails()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Ready
        });
        var gameService = new FakeGameService(GameState.Ready);
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FailingInitializeHomeUseCase());
        viewModel.ApplyAuthenticatedSession("token", "Erwann", "account:1", 1);

        await viewModel.InitializeAsync();

        Assert.False(viewModel.IsIntegrityChecking);
        Assert.False(viewModel.IsVerifying);
        Assert.True(viewModel.CanPlay);
        Assert.False(gameService.VerifyIntegrityCalled);
        Assert.Equal("Initialization failed.", viewModel.ErrorMessage);
    }

    [Fact]
    public async Task InitializeIgnoresLegacyIntegrityGenerationSetting()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Ready,
            VerifiedIntegrityGeneration = 1
        });
        var gameService = new FakeGameService(GameState.Ready);
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        await viewModel.InitializeAsync();

        Assert.False(gameService.VerifyIntegrityCalled);
        Assert.False(viewModel.IsIntegrityChecking);
    }

    [Fact]
    public async Task InitializeDoesNotAutoRepairFromAutomaticIntegritySweep()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Ready
        });
        var gameService = new FakeGameService(GameState.Ready)
        {
            VerifyIntegrityResult = false
        };
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        await viewModel.InitializeAsync();

        Assert.False(gameService.VerifyIntegrityCalled);
        Assert.False(gameService.RepairCalled);
        Assert.Equal(0, settings.Current.VerifiedIntegrityGeneration);
        Assert.False(viewModel.IsIntegrityChecking);
    }

    [Fact]
    public async Task InitializeDoesNotAutoSignInWhenAuthenticatedSessionAlreadyExists()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            AutoLoginEnabled = true,
            CachedGameState = GameState.Ready
        });
        var gameService = new FakeGameService(GameState.Ready);
        var autoSignIn = new ThrowingAutoSignInUseCase();
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            autoSignIn,
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        viewModel.ApplyAuthenticatedSession("active-token", "Erwann");
        await viewModel.InitializeAsync();

        Assert.True(viewModel.IsLoggedIn);
        Assert.Equal("Erwann", viewModel.LoggedInUsername);
        Assert.False(autoSignIn.ExecuteCalled);
    }

    [Fact]
    public async Task InitializeDoesNotWaitForNewsBeforeAutoSignIn()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            AutoLoginEnabled = true,
            CachedGameState = GameState.Ready
        });
        var gameService = new FakeGameService(GameState.Ready);
        var newsService = new BlockingNewsService();
        var autoSignIn = new FakeAutoSignInUseCase(
            ApplicationResult<AuthResult>.Ok(AuthResult.Successful("token", "Erwann", 42)));
        var heartbeatClient = new FakeHeartbeatClient();
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            newsService,
            settings,
            new FakeSignInUseCase(),
            autoSignIn,
            new FakeSignOutUseCase(),
            heartbeatClient,
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        var initializeTask = viewModel.InitializeAsync();
        var completedTask = await Task.WhenAny(initializeTask, Task.Delay(500));

        Assert.Same(initializeTask, completedTask);
        Assert.True(viewModel.IsLoggedIn);
        Assert.Equal("Erwann", viewModel.LoggedInUsername);
        Assert.True(heartbeatClient.IsRunning);
        Assert.True(newsService.ExecuteCalled);
    }

    [Fact]
    public async Task InitializeDoesNotWaitForLinkedAccountSyncBeforeShowingHomeAndNews()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Ready,
            VerifiedIntegrityGeneration = 1
        });
        var gameService = new FakeGameService(GameState.Ready);
        var newsService = new BlockingNewsService();
        var linkedAccountSync = new BlockingSyncLinkedAccountUseCase();
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            newsService,
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            linkedAccountSync,
            new FakeInitializeHomeUseCase(gameService.GameInfo));
        viewModel.ApplyAuthenticatedSession("owner-token", "Erwann", "account:1", 1);

        var initializeTask = viewModel.InitializeAsync();
        await linkedAccountSync.Started.Task;
        var completedTask = await Task.WhenAny(initializeTask, Task.Delay(500));

        try
        {
            Assert.Same(initializeTask, completedTask);
            Assert.True(viewModel.IsHomeReady);
            Assert.True(newsService.ExecuteCalled);
            Assert.True(linkedAccountSync.SyncExistingCalled);
        }
        finally
        {
            linkedAccountSync.Complete();
            await initializeTask;
        }
    }

    [Fact]
    public async Task InitializeShowsHomeBeforeBackgroundNewsCompletes()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Ready
        });
        var gameService = new FakeGameService(GameState.Ready);
        var newsService = new ControlledNewsService();
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            newsService,
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        await viewModel.InitializeAsync();

        Assert.True(viewModel.News.IsNewsLoading);
        Assert.True(viewModel.IsHomeReady);

        newsService.Complete(
        [
            new LatestNewsInfo
            {
                Title = "Loaded news",
                Summary = "Ready",
                Text = "The news body is now available.",
                Image = "/images/news.png"
            }
        ]);

        await WaitUntilAsync(() => !viewModel.News.IsNewsLoading);
        Assert.True(viewModel.IsHomeReady);
        Assert.Equal("Loaded news", viewModel.News.LatestNewsTitle);
    }

    [Fact]
    public void DownloadProgressIsVisibleOnlyDuringActiveDownloadStates()
    {
        var viewModel = CreateViewModel(new FakeGameService(GameState.Ready));

        viewModel.GameInfo = new GameInfo { State = GameState.Ready };
        Assert.False(viewModel.ShowDownloadProgress);

        viewModel.GameInfo = new GameInfo { State = GameState.NotInstalled };
        Assert.False(viewModel.ShowDownloadProgress);

        viewModel.GameInfo = new GameInfo { State = GameState.UpdateAvailable };
        Assert.False(viewModel.ShowDownloadProgress);

        viewModel.GameInfo = new GameInfo { State = GameState.Downloading };
        Assert.True(viewModel.ShowDownloadProgress);

        viewModel.GameInfo = new GameInfo { State = GameState.Installing };
        Assert.True(viewModel.ShowDownloadProgress);
    }

    [Fact]
    public void DownloadProgressDisplayDoesNotShowNoneWhileWaitingForFirstProgressEvent()
    {
        var viewModel = CreateViewModel(new FakeGameService(GameState.Downloading));

        viewModel.GameInfo = new GameInfo { State = GameState.Downloading };

        Assert.True(viewModel.ShowDownloadProgress);
        Assert.Equal("Calculating...", viewModel.DisplayDownloadFileName);
        Assert.Equal("Calculating...", viewModel.DisplayDownloadTotalSize);
        Assert.Equal("0.0%", viewModel.DisplayDownloadPercent);
        Assert.Equal("Calculating...", viewModel.DisplayDownloadSpeed);
        Assert.True(viewModel.DisplayDownloadProgressPercentage > 0);
    }

    [Fact]
    public void DownloadProgressSizeDisplaysRemainingBytes()
    {
        var viewModel = CreateViewModel(new FakeGameService(GameState.Downloading));

        viewModel.GameInfo = new GameInfo { State = GameState.Downloading };
        viewModel.DownloadProgress = new DownloadProgress
        {
            FileName = "NSmpData09.NOS",
            BytesDownloaded = 2L * 1024 * 1024 * 1024,
            TotalBytes = 8L * 1024 * 1024 * 1024
        };

        Assert.Equal("6 GB", viewModel.DisplayDownloadTotalSize);
    }

    [Fact]
    public void DownloadProgressFinalizingDisplaysFinalizingInsteadOfSpeed()
    {
        var viewModel = CreateViewModel(new FakeGameService(GameState.Downloading));

        viewModel.GameInfo = new GameInfo { State = GameState.Downloading };
        viewModel.DownloadProgress = new DownloadProgress
        {
            FileName = "client.exe",
            BytesDownloaded = 100,
            TotalBytes = 100,
            SpeedBytesPerSecond = 123,
            IsFinalizing = true
        };

        Assert.Equal("Finalizing...", viewModel.DisplayDownloadFileName);
        Assert.Equal("Finalizing...", viewModel.DisplayDownloadSpeed);
        Assert.Equal(string.Create(CultureInfo.CurrentCulture, $"{100d:0.0}%"), viewModel.DisplayDownloadPercent);
    }

    [Fact]
    public void ReadyPlayButtonTextUsesPlayLabel()
    {
        var viewModel = CreateViewModel(new FakeGameService(GameState.Ready));

        viewModel.GameInfo = new GameInfo { State = GameState.Ready };
        viewModel.IsLoggedIn = true;

        Assert.Equal("Play", viewModel.PlayButtonText);
    }

    [Fact]
    public void GameStateChangedUpdatesButtonsThroughUiDispatcher()
    {
        var gameService = new FakeGameService(GameState.Running)
        {
            RunningInstanceCount = 1
        };
        var dispatcher = new RecordingUiDispatcher();
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            new FakeSettingsRepository(new LauncherSettings()),
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            dispatcher,
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        viewModel.ApplyAuthenticatedSession("token", "admin", "account:1", 1);

        gameService.RaiseGameStateChanged(GameState.Ready);

        Assert.Equal(1, dispatcher.InvokeCount);
        Assert.True(viewModel.CanPlay);
        Assert.Equal("Play", viewModel.PlayButtonText);
    }

    [Fact]
    public void GameStateChangedNotifiesNestedGameStateBindingsWhenGameInfoInstanceIsReused()
    {
        var gameService = new FakeGameService(GameState.UpdateAvailable);
        var viewModel = CreateViewModel(gameService);
        viewModel.ApplyAuthenticatedSession("token", "admin", "account:7", 7);
        viewModel.GameInfo = gameService.GameInfo;

        var changedProperties = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        gameService.RaiseGameStateChanged(GameState.Downloading);

        Assert.True(viewModel.ShowDownloadProgress);
        Assert.Equal("Downloading", viewModel.PlayButtonText);
        Assert.Contains(nameof(HomeViewModel.GameInfo), changedProperties);
        Assert.Contains(nameof(HomeViewModel.ShowDownloadProgress), changedProperties);
        Assert.Contains(nameof(HomeViewModel.DisplayDownloadFileName), changedProperties);
    }

    [Fact]
    public void GameErrorStateShowsDiagnosticMessage()
    {
        var gameService = new FakeGameService(GameState.Ready);
        var viewModel = CreateViewModel(gameService);

        gameService.GameInfo.LastErrorMessage = "Download failed: CDN 403 at https://cdn.arcanegn.com/client/data/missing.bin";
        gameService.RaiseGameStateChanged(GameState.Error);

        Assert.Equal(
            "Download failed: CDN 403 at https://cdn.arcanegn.com/client/data/missing.bin",
            viewModel.ErrorMessage);
        Assert.Equal("Repair", viewModel.PlayButtonText);
        Assert.True(viewModel.CanPlay);
    }

    [Fact]
    public void DownloadProgressStaysVisibleWhenDownloadFailsBeforeFirstProgressEvent()
    {
        var gameService = new FakeGameService(GameState.UpdateAvailable);
        var viewModel = CreateViewModel(gameService);

        gameService.RaiseGameStateChanged(GameState.Downloading);

        Assert.True(viewModel.ShowDownloadProgress);
        Assert.Null(viewModel.DownloadProgress);

        gameService.GameInfo.LastErrorMessage = "Download failed: unable to fetch manifest.";
        gameService.RaiseGameStateChanged(GameState.Error);

        Assert.True(viewModel.ShowDownloadProgress);
        Assert.Equal("Download failed: unable to fetch manifest.", viewModel.ErrorMessage);
    }

    [Fact]
    public async Task ControlledDownloadFailureReproductionKeepsProgressVisibleAndShowsError()
    {
        var installPath = Path.Combine(Path.GetTempPath(), "ArcaneHomeVmRepro", Guid.NewGuid().ToString("N"));
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = installPath,
            GameUpdatesEnabled = true,
            ParallelDownloads = 1
        });
        var cloudStorage = new ControlledFailingCloudStorageService();
        var downloadService = new DownloadService(cloudStorage, settingsRepository: settings);
        var gameService = new GameService(
            cloudStorage,
            downloadService,
            settings,
            new ReproGameforgeLauncherEmulatorFactory(),
            new ReproGameClientLifetimeMonitor());
        var viewModel = new HomeViewModel(
            gameService,
            downloadService,
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        try
        {
            var install = gameService.InstallGameAsync(null, CancellationToken.None);
            await cloudStorage.ProgressWasReported.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(GameState.Downloading, viewModel.GameInfo.State);
            Assert.True(viewModel.ShowDownloadProgress);
            Assert.NotNull(viewModel.DownloadProgress);

            cloudStorage.ReleaseFailure();
            await install.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(GameState.Error, viewModel.GameInfo.State);
            Assert.True(viewModel.ShowDownloadProgress);
            Assert.Contains("controlled repro fallback failure", viewModel.ErrorMessage);
        }
        finally
        {
            if (Directory.Exists(installPath))
                Directory.Delete(installPath, true);
        }
    }

    [Fact]
    public async Task ControlledManifestFailureBeforeFirstProgressReproductionKeepsProgressVisibleAndShowsError()
    {
        var installPath = Path.Combine(Path.GetTempPath(), "ArcaneHomeVmManifestRepro", Guid.NewGuid().ToString("N"));
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = installPath,
            GameUpdatesEnabled = true,
            ParallelDownloads = 1
        });
        var cloudStorage = new ControlledManifestFailureCloudStorageService();
        var downloadService = new DownloadService(cloudStorage, settingsRepository: settings);
        var gameService = new GameService(
            cloudStorage,
            downloadService,
            settings,
            new ReproGameforgeLauncherEmulatorFactory(),
            new ReproGameClientLifetimeMonitor());
        var viewModel = new HomeViewModel(
            gameService,
            downloadService,
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        try
        {
            var install = gameService.InstallGameAsync(null, CancellationToken.None);
            await cloudStorage.ManifestRequested.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(GameState.Downloading, viewModel.GameInfo.State);
            Assert.True(viewModel.ShowDownloadProgress);
            Assert.Null(viewModel.DownloadProgress);
            Assert.Equal("Calculating...", viewModel.DisplayDownloadFileName);

            cloudStorage.ReleaseFailure();
            await Assert.ThrowsAsync<HttpRequestException>(
                async () => await install.WaitAsync(TimeSpan.FromSeconds(5)));

            Assert.Equal(GameState.Error, viewModel.GameInfo.State);
            Assert.True(viewModel.ShowDownloadProgress);
            Assert.Null(viewModel.DownloadProgress);
            Assert.Contains("Unable to fetch manifest", viewModel.ErrorMessage);
            Assert.Contains("controlled manifest failure after startup delay", viewModel.ErrorMessage);
        }
        finally
        {
            if (Directory.Exists(installPath))
                Directory.Delete(installPath, true);
        }
    }

    [Fact]
    public async Task SessionInvalidatedRefreshesSavedSessionInsteadOfDisablingPlay()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            AutoLoginEnabled = true,
            CachedGameState = GameState.Ready
        });
        var gameService = new FakeGameService(GameState.Ready);
        var autoSignIn = new FakeAutoSignInUseCase(
            ApplicationResult<AuthResult>.Ok(
                AuthResult.Successful("fresh-token", "admin", 7).WithAccountSlotId("account:7")));
        var signOut = new FakeSignOutUseCase();
        var heartbeatClient = new FakeHeartbeatClient();
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            autoSignIn,
            signOut,
            heartbeatClient,
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        viewModel.ApplyAuthenticatedSession("old-token", "admin", "account:7", 7);
        viewModel.GameInfo = gameService.GameInfo;

        heartbeatClient.RaiseSessionInvalidated("Session invalidated - you may have logged in from another device");
        await WaitUntilAsync(() => heartbeatClient.LastStartedToken == "fresh-token");

        Assert.Equal("account:7", autoSignIn.AccountId);
        Assert.False(signOut.ExecuteCalled);
        Assert.True(viewModel.IsLoggedIn);
        Assert.Equal("admin", viewModel.LoggedInUsername);
        Assert.True(viewModel.CanPlay);
        Assert.Equal("Play", viewModel.PlayButtonText);
        Assert.Equal("fresh-token", heartbeatClient.LastStartedToken);
    }

    [Fact]
    public void HeartbeatConnectionLossShowsRetryLaterMessageAndKeepsPlayEnabled()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Ready
        });
        var gameService = new FakeGameService(GameState.Ready);
        var signOut = new FakeSignOutUseCase();
        var heartbeatClient = new FakeHeartbeatClient();
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            signOut,
            heartbeatClient,
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        viewModel.ApplyAuthenticatedSession("token", "admin", "account:7", 7);
        viewModel.GameInfo = gameService.GameInfo;

        heartbeatClient.RaiseSessionInvalidated("Lost connection to server");

        Assert.False(signOut.ExecuteCalled);
        Assert.True(viewModel.IsLoggedIn);
        Assert.True(viewModel.CanPlay);
        Assert.Equal("Play", viewModel.PlayButtonText);
        Assert.Equal("Please try again later", viewModel.ErrorMessage);
    }

    [Fact]
    public async Task SuccessfulPlayClearsTransientHeartbeatError()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Ready
        });
        var gameService = new FakeGameService(GameState.Ready);
        var heartbeatClient = new FakeHeartbeatClient();
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            heartbeatClient,
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo, gameService),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        viewModel.ApplyAuthenticatedSession("token", "admin", "account:7", 7);
        viewModel.GameInfo = gameService.GameInfo;
        heartbeatClient.RaiseSessionInvalidated("Lost connection to server");

        await viewModel.PlayCommand.ExecuteAsync(null);

        Assert.Null(viewModel.ErrorMessage);
        Assert.Equal("Running...", viewModel.PlayButtonText);
    }

    [Fact]
    public async Task HeartbeatValidationFailureShowsRetryLaterMessage()
    {
        var gameService = new FakeGameService(GameState.Ready);
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            new FakeSettingsRepository(new LauncherSettings()),
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FailingPlayGameUseCase("Auth.HeartbeatFailed", "Unable to validate the launcher session. Please sign in again."),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        viewModel.ApplyAuthenticatedSession("token", "admin", "account:7", 7);
        viewModel.GameInfo = gameService.GameInfo;

        await viewModel.PlayCommand.ExecuteAsync(null);

        Assert.Equal("Please try again later", viewModel.ErrorMessage);
    }

    [Fact]
    public async Task InitializeShowsCreateSecondAccountWhenNoLinkedAccountIsConfigured()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Ready
        });
        settings.Current.SavedAccounts.Add(LauncherAccountProfile.FromCredentials(
            "account:7",
            "admin",
            "admin",
            7));
        var gameService = new FakeGameService(GameState.Ready);
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        viewModel.ApplyAuthenticatedSession("owner-token", "admin", "account:7", 7);
        await viewModel.InitializeAsync();

        Assert.True(viewModel.CanUseSecondAccount);
        Assert.Equal("Create second account", viewModel.SecondAccountButtonText);
    }

    [Fact]
    public async Task InitializeSyncsExistingLinkedAccountFromServer()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Ready
        });
        settings.Current.SavedAccounts.Add(LauncherAccountProfile.FromCredentials(
            "account:7",
            "admin",
            "admin",
            7));
        var gameService = new FakeGameService(GameState.Ready);
        var linkedAccountUseCase = new FakeCreateLinkedAccountUseCase(
            AuthResult.Successful("linked-token", "admin_2", 8).WithAccountSlotId("account:8"),
            settings);
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            linkedAccountUseCase,
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        viewModel.ApplyAuthenticatedSession("owner-token", "admin", "account:7", 7);
        await viewModel.InitializeAsync();

        Assert.True(linkedAccountUseCase.SyncExistingCalled);
        Assert.Equal("owner-token", linkedAccountUseCase.SyncOwnerToken);
        Assert.Equal(7, linkedAccountUseCase.SyncOwnerAccountId);
        Assert.Equal("Play second account", viewModel.SecondAccountButtonText);
        Assert.True(viewModel.CanUseSecondAccount);
    }

    [Fact]
    public void SecondAccountButtonIsHiddenUntilGameCanBePlayed()
    {
        var viewModel = CreateViewModel(new FakeGameService(GameState.UpdateAvailable));

        viewModel.ApplyAuthenticatedSession("owner-token", "admin", "account:7", 7);
        viewModel.GameInfo = new GameInfo { State = GameState.UpdateAvailable };
        Assert.False(viewModel.ShowSecondAccountButton);

        viewModel.GameInfo = new GameInfo { State = GameState.Downloading };
        Assert.False(viewModel.ShowSecondAccountButton);

        viewModel.GameInfo = new GameInfo { State = GameState.Ready };
        Assert.True(viewModel.ShowSecondAccountButton);
    }

    [Fact]
    public async Task InitializeStartsGameUpdateAutomaticallyWhenUpdateIsAvailable()
    {
        var gameInfo = new GameInfo { State = GameState.UpdateAvailable };
        var gameService = new FakeGameService(GameState.UpdateAvailable);
        var playGameUseCase = new AutoUpdatePlayGameUseCase(gameInfo);
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            new FakeSettingsRepository(new LauncherSettings
            {
                InstallPath = @"D:\Arcane",
                AutoUpdate = true,
                CachedGameState = GameState.UpdateAvailable
            }),
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            playGameUseCase,
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameInfo));

        await viewModel.InitializeAsync();

        Assert.True(playGameUseCase.ExecuteCalled);
        Assert.Equal(GameState.Ready, viewModel.GameInfo.State);
        Assert.Equal("Play", viewModel.PlayButtonText);
    }

    [Fact]
    public async Task SecondAccountCommandCreatesLinkedAccountWithoutLaunchingWhenMissing()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Running
        });
        var gameService = new FakeGameService(GameState.Running)
        {
            RunningInstanceCount = 1,
            MaxRunningInstances = 2
        };
        var playGameUseCase = new FakePlayGameUseCase(gameService.GameInfo, gameService);
        var createLinkedAccount = new FakeCreateLinkedAccountUseCase(
            AuthResult.Successful("linked-token", "admin_2", 8).WithAccountSlotId("account:8"));
        var dialogService = new FakeUserDialogService("admin_second");
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            playGameUseCase,
            createLinkedAccount,
            new FakeInitializeHomeUseCase(gameService.GameInfo),
            dialogService);

        viewModel.ApplyAuthenticatedSession("owner-token", "admin", "account:7", 7);
        await viewModel.InitializeAsync();

        await viewModel.SecondAccountCommand.ExecuteAsync(null);

        Assert.True(createLinkedAccount.ExecuteCalled);
        Assert.Equal("owner-token", createLinkedAccount.OwnerToken);
        Assert.Equal(7, createLinkedAccount.OwnerAccountId);
        Assert.Equal("admin_second", createLinkedAccount.Username);
        Assert.Equal("admin_2", dialogService.InitialValue);
        Assert.False(playGameUseCase.ExecuteCalled);
        Assert.Equal("Play second account", viewModel.SecondAccountButtonText);
        Assert.True(viewModel.CanUseSecondAccount);
    }

    [Fact]
    public async Task SecondAccountCommandRefreshesOwnerSessionAndRetriesCreateWhenUnauthorized()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Running
        });
        var gameService = new FakeGameService(GameState.Running)
        {
            RunningInstanceCount = 1,
            MaxRunningInstances = 2
        };
        var playGameUseCase = new FakePlayGameUseCase(gameService.GameInfo, gameService);
        var createLinkedAccount = new FakeCreateLinkedAccountUseCase(
            ApplicationResult<AuthResult>.Fail(
                "Auth.SessionExpired",
                "Your session has expired. Please sign in again."),
            ApplicationResult<AuthResult>.Ok(
                AuthResult.Successful("linked-token", "admin_2", 8).WithAccountSlotId("account:8")));
        var autoSignIn = new FakeAutoSignInUseCase(
            ApplicationResult<AuthResult>.Ok(
                AuthResult.Successful("fresh-owner-token", "admin", 7).WithAccountSlotId("account:7")));
        var heartbeatClient = new FakeHeartbeatClient();
        var dialogService = new FakeUserDialogService("admin_second");
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            autoSignIn,
            new FakeSignOutUseCase(),
            heartbeatClient,
            new ImmediateUiDispatcher(),
            playGameUseCase,
            createLinkedAccount,
            new FakeInitializeHomeUseCase(gameService.GameInfo),
            dialogService);

        viewModel.ApplyAuthenticatedSession("stale-owner-token", "admin", "account:7", 7);
        await viewModel.InitializeAsync();

        await viewModel.SecondAccountCommand.ExecuteAsync(null);

        Assert.Equal(2, createLinkedAccount.ExecuteCallCount);
        Assert.Equal(["stale-owner-token", "fresh-owner-token"], createLinkedAccount.OwnerTokens);
        Assert.True(autoSignIn.ExecuteCalled);
        Assert.Equal("account:7", autoSignIn.AccountId);
        Assert.Equal("fresh-owner-token", heartbeatClient.LastStartedToken);
        Assert.Null(dialogService.WarningMessage);
        Assert.False(playGameUseCase.ExecuteCalled);
        Assert.Equal("Play second account", viewModel.SecondAccountButtonText);
    }

    [Fact]
    public async Task SecondAccountCommandDoesNotCreateWhenUsernamePromptIsCanceled()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Ready
        });
        var gameService = new FakeGameService(GameState.Ready);
        var playGameUseCase = new FakePlayGameUseCase(gameService.GameInfo, gameService);
        var createLinkedAccount = new FakeCreateLinkedAccountUseCase();
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            playGameUseCase,
            createLinkedAccount,
            new FakeInitializeHomeUseCase(gameService.GameInfo),
            new FakeUserDialogService(null));

        viewModel.ApplyAuthenticatedSession("owner-token", "admin", "account:7", 7);
        await viewModel.InitializeAsync();

        await viewModel.SecondAccountCommand.ExecuteAsync(null);

        Assert.False(createLinkedAccount.ExecuteCalled);
        Assert.False(playGameUseCase.ExecuteCalled);
    }

    [Fact]
    public async Task SecondAccountCommandShowsWarningWhenCreateThrows()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Running
        });
        var gameService = new FakeGameService(GameState.Running)
        {
            RunningInstanceCount = 1,
            MaxRunningInstances = 2
        };
        var playGameUseCase = new FakePlayGameUseCase(gameService.GameInfo, gameService);
        var createLinkedAccount = new FakeCreateLinkedAccountUseCase(new InvalidOperationException("api failed"));
        var dialogService = new FakeUserDialogService("admin_second");
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            playGameUseCase,
            createLinkedAccount,
            new FakeInitializeHomeUseCase(gameService.GameInfo),
            dialogService);

        viewModel.ApplyAuthenticatedSession("owner-token", "admin", "account:7", 7);
        await viewModel.InitializeAsync();
        await viewModel.SecondAccountCommand.ExecuteAsync(null);

        Assert.True(createLinkedAccount.ExecuteCalled);
        Assert.False(playGameUseCase.ExecuteCalled);
        Assert.Equal("Create second account", dialogService.WarningTitle);
        Assert.Equal("api failed", dialogService.WarningMessage);
    }

    [Fact]
    public async Task SecondAccountCommandLaunchesConfiguredLinkedAccount()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Running
        });
        settings.Current.SavedAccounts.Add(new LauncherAccountProfile
        {
            Id = "account:8",
            Username = "admin_2",
            DisplayName = "admin_2",
            AccountId = 8,
            IsLinkedAccount = true,
            LinkedOwnerAccountId = 7
        });
        var gameService = new FakeGameService(GameState.Running)
        {
            RunningInstanceCount = 1,
            MaxRunningInstances = 2
        };
        var playGameUseCase = new FakePlayGameUseCase(gameService.GameInfo, gameService);
        var createLinkedAccount = new FakeCreateLinkedAccountUseCase();
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            playGameUseCase,
            createLinkedAccount,
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        viewModel.ApplyAuthenticatedSession("owner-token", "admin", "account:7", 7);
        await viewModel.InitializeAsync();

        Assert.Equal("Play second account", viewModel.SecondAccountButtonText);
        await viewModel.SecondAccountCommand.ExecuteAsync(null);

        Assert.False(createLinkedAccount.ExecuteCalled);
        Assert.True(playGameUseCase.ExecuteCalled);
        Assert.Null(playGameUseCase.Token);
        Assert.Equal("admin_2", playGameUseCase.AccountName);
        Assert.Equal("account:8", playGameUseCase.AccountId);
        Assert.Equal(8, playGameUseCase.AccountNumericId);
        Assert.Equal("Running...", viewModel.SecondAccountButtonText);
        Assert.Equal("Play", viewModel.PlayButtonText);
        Assert.True(viewModel.CanPlay);
    }

    [Fact]
    public async Task InitializeShowsOnlySecondAccountRunningWhenLinkedAccountIsRunning()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Running
        });
        settings.Current.SavedAccounts.Add(new LauncherAccountProfile
        {
            Id = "account:8",
            Username = "admin_2",
            DisplayName = "admin_2",
            AccountId = 8,
            IsLinkedAccount = true,
            LinkedOwnerAccountId = 7
        });
        var gameService = new FakeGameService(GameState.Running)
        {
            RunningInstanceCount = 1,
            MaxRunningInstances = 2
        };
        gameService.MarkAccountRunning("account:8");
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo, gameService),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        viewModel.ApplyAuthenticatedSession("owner-token", "admin", "account:7", 7);
        await viewModel.InitializeAsync();

        Assert.Equal("Play", viewModel.PlayButtonText);
        Assert.True(viewModel.CanPlay);
        Assert.Equal("Running...", viewModel.SecondAccountButtonText);
        Assert.False(viewModel.CanUseSecondAccount);
    }

    [Fact]
    public async Task InitializeShowsOnlyMainAccountRunningWhenCurrentAccountIsRunning()
    {
        var settings = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"D:\Arcane",
            CachedGameState = GameState.Running
        });
        settings.Current.SavedAccounts.Add(new LauncherAccountProfile
        {
            Id = "account:8",
            Username = "admin_2",
            DisplayName = "admin_2",
            AccountId = 8,
            IsLinkedAccount = true,
            LinkedOwnerAccountId = 7
        });
        var gameService = new FakeGameService(GameState.Running)
        {
            RunningInstanceCount = 1,
            MaxRunningInstances = 2
        };
        gameService.MarkAccountRunning("account:7");
        var viewModel = new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            settings,
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo, gameService),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        viewModel.ApplyAuthenticatedSession("owner-token", "admin", "account:7", 7);
        await viewModel.InitializeAsync();

        Assert.Equal("Running...", viewModel.PlayButtonText);
        Assert.False(viewModel.CanPlay);
        Assert.Equal("Play second account", viewModel.SecondAccountButtonText);
        Assert.True(viewModel.CanUseSecondAccount);
    }

    private static HomeViewModel CreateViewModel(FakeGameService gameService)
    {
        return new HomeViewModel(
            gameService,
            new FakeDownloadService(),
            new FakeLocalizationService(),
            new FakeNewsService(),
            new FakeSettingsRepository(new LauncherSettings()),
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeSignOutUseCase(),
            new FakeHeartbeatClient(),
            new ImmediateUiDispatcher(),
            new FakePlayGameUseCase(gameService.GameInfo),
            new FakeCreateLinkedAccountUseCase(),
            new FakeInitializeHomeUseCase(gameService.GameInfo));
    }

    private sealed class ControlledFailingCloudStorageService : ICloudStorageService
    {
        private readonly TaskCompletionSource _releaseFailure = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly byte[] _contents = "controlled payload"u8.ToArray();

        public TaskCompletionSource ProgressWasReported { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ReleaseFailure()
        {
            _releaseFailure.TrySetResult();
        }

        public Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
        {
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(_contents)).ToLowerInvariant();
            return Task.FromResult<GameManifest?>(new GameManifest
            {
                Version = "controlled-repro",
                TotalSize = _contents.Length,
                Files =
                [
                    new FileEntry
                    {
                        Path = "data/repro.bin",
                        Hash = hash,
                        Size = _contents.Length,
                        Chunks =
                        [
                            new ChunkInfo
                            {
                                Index = 0,
                                Offset = 0,
                                Size = _contents.Length,
                                Hash = hash
                            }
                        ]
                    }
                ]
            });
        }

        public async Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            progress?.Report(new DownloadProgress
            {
                FileName = Path.GetFileName(remotePath),
                BytesDownloaded = 1,
                TotalBytes = _contents.Length
            });
            ProgressWasReported.TrySetResult();
            await _releaseFailure.Task.WaitAsync(cancellationToken);
            throw new IOException("controlled repro fallback failure");
        }

        public async Task<string?> DownloadChunkAsync(
            string remotePath,
            string localPath,
            long offset,
            long length,
            CancellationToken cancellationToken = default,
            IProgress<long>? progress = null)
        {
            progress?.Report(1);
            ProgressWasReported.TrySetResult();
            await _releaseFailure.Task.WaitAsync(cancellationToken);
            throw new IOException("controlled repro chunk failure");
        }

        public Task<bool> FileExistsAsync(string remotePath, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(true);
        }

        public Task<string> GetFileHashAsync(string remotePath, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(string.Empty);
        }
    }

    private sealed class ControlledManifestFailureCloudStorageService : ICloudStorageService
    {
        private readonly TaskCompletionSource _releaseFailure = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ManifestRequested { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ReleaseFailure()
        {
            _releaseFailure.TrySetResult();
        }

        public async Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
        {
            ManifestRequested.TrySetResult();
            await _releaseFailure.Task.WaitAsync(cancellationToken);
            throw new HttpRequestException("controlled manifest failure after startup delay");
        }

        public Task<string?> DownloadFileAsync(
            string remotePath,
            string localPath,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("The manifest-failure repro never starts file downloads.");
        }

        public Task<string?> DownloadChunkAsync(
            string remotePath,
            string localPath,
            long offset,
            long length,
            CancellationToken cancellationToken = default,
            IProgress<long>? progress = null)
        {
            throw new NotSupportedException("The manifest-failure repro never starts chunk downloads.");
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

    private sealed class ReproGameforgeLauncherEmulatorFactory : IGameforgeLauncherEmulatorFactory
    {
        public IGameforgeLauncherEmulator Create(
            string accountName,
            string token,
            string installPath,
            string? gameExecutable = null,
            string? lifetimePipeName = null)
        {
            throw new NotSupportedException("The controlled install-failure repro never launches the game.");
        }
    }

    private sealed class ReproGameClientLifetimeMonitor : IGameClientLifetimeMonitor
    {
        public string CreatePipeName(string? accountId) => "controlled-repro";
        public IGameClientLifetimeLease Watch(string pipeName, Action<string> onClosed)
        {
            throw new NotSupportedException("The controlled install-failure repro never launches the game.");
        }
    }

    private sealed class FakeGameService : IGameService
    {
        private readonly HashSet<string> _runningAccountIds = new(StringComparer.Ordinal);

        public FakeGameService(GameState state)
        {
            GameInfo.State = state;
        }

        public GameInfo GameInfo { get; } = new();
        public int RunningInstanceCount { get; set; }
        public int MaxRunningInstances { get; set; } = 2;
        public bool IsAccountRunning(string? accountId) =>
            !string.IsNullOrWhiteSpace(accountId) && _runningAccountIds.Contains(accountId);
        public void MarkAccountRunning(string? accountId)
        {
            if (string.IsNullOrWhiteSpace(accountId))
                return;

            _runningAccountIds.Add(accountId);
            RunningInstanceCount = Math.Max(RunningInstanceCount, _runningAccountIds.Count);
            GameInfo.State = GameState.Running;
        }
        private event EventHandler<GameState>? GameStateChangedHandlers;
        public event EventHandler<GameState>? GameStateChanged
        {
            add => GameStateChangedHandlers += value;
            remove => GameStateChangedHandlers -= value;
        }
        public void RaiseGameStateChanged(GameState state)
        {
            GameInfo.State = state;
            GameStateChangedHandlers?.Invoke(this, state);
        }
        public bool VerifyIntegrityCalled { get; private set; }
        public bool RepairCalled { get; private set; }
        public bool VerifyIntegrityResult { get; set; } = true;
        public Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task InstallGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> VerifyIntegrityAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        {
            VerifyIntegrityCalled = true;
            return Task.FromResult(VerifyIntegrityResult);
        }
        public Task RepairGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            RepairCalled = true;
            return Task.CompletedTask;
        }
        public Task LaunchGameAsync(string? token = null, string? accountName = null, string? accountId = null, long? accountNumericId = null) => Task.CompletedTask;
        public Task UninstallGameAsync() => Task.CompletedTask;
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
        public Task StartDownloadAsync(GameManifest manifest, string destinationPath, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PauseDownloadAsync() => Task.CompletedTask;
        public Task ResumeDownloadAsync() => Task.CompletedTask;
        public Task CancelDownloadAsync() => Task.CompletedTask;
    }

    private sealed class FakeNewsService : INewsService
    {
        public Task<IReadOnlyList<LatestNewsInfo>> GetLatestNewsAsync(int limit = 1)
        {
            return Task.FromResult<IReadOnlyList<LatestNewsInfo>>([]);
        }
    }

    private sealed class BlockingNewsService : INewsService
    {
        private readonly TaskCompletionSource<IReadOnlyList<LatestNewsInfo>> _completion = new();

        public bool ExecuteCalled { get; private set; }

        public Task<IReadOnlyList<LatestNewsInfo>> GetLatestNewsAsync(int limit = 1)
        {
            ExecuteCalled = true;
            return _completion.Task;
        }
    }

    private sealed class ControlledNewsService : INewsService
    {
        private readonly TaskCompletionSource<IReadOnlyList<LatestNewsInfo>> _completion = new();

        public Task<IReadOnlyList<LatestNewsInfo>> GetLatestNewsAsync(int limit = 1)
        {
            return _completion.Task;
        }

        public void Complete(IReadOnlyList<LatestNewsInfo> news)
        {
            _completion.SetResult(news);
        }
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        public FakeSettingsRepository(LauncherSettings settings)
        {
            Current = Clone(settings);
        }

        public LauncherSettings Current { get; private set; }

        public Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(Clone(Current));
        }

        public Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken)
        {
            Current = Clone(settings);
            return Task.CompletedTask;
        }

        public void Replace(LauncherSettings settings)
        {
            Current = Clone(settings);
        }

        private static LauncherSettings Clone(LauncherSettings settings)
        {
            return new LauncherSettings
            {
                InstallPath = settings.InstallPath,
                Theme = settings.Theme,
                Language = settings.Language,
                AutoUpdate = settings.AutoUpdate,
                GameUpdatesEnabled = settings.GameUpdatesEnabled,
                MinimizeToTray = settings.MinimizeToTray,
                MaxDownloadSpeedBytesPerSecond = settings.MaxDownloadSpeedBytesPerSecond,
                ParallelDownloads = settings.ParallelDownloads,
                CachedGameState = settings.CachedGameState,
                CachedInstalledVersion = settings.CachedInstalledVersion,
                VerifiedIntegrityGeneration = settings.VerifiedIntegrityGeneration,
                AutoLoginEnabled = settings.AutoLoginEnabled,
                LastUsername = settings.LastUsername,
                SelectedAccountId = settings.SelectedAccountId,
                SavedAccounts = settings.SavedAccounts
                    .Select(account => new LauncherAccountProfile
                    {
                        Id = account.Id,
                        Username = account.Username,
                        DisplayName = account.DisplayName,
                        AccountId = account.AccountId,
                        IsLinkedAccount = account.IsLinkedAccount,
                        LinkedOwnerAccountId = account.LinkedOwnerAccountId,
                        LastUsedAt = account.LastUsedAt
                    })
                    .ToList(),
                AuthServerUrl = settings.AuthServerUrl,
                NewsApiUrl = settings.NewsApiUrl,
                NewsManifestUrl = settings.NewsManifestUrl,
                FullScreen = settings.FullScreen,
                GraphicsMode = settings.GraphicsMode,
                ScreenSize = settings.ScreenSize,
                ScreenBitDepth = settings.ScreenBitDepth,
                SoundFxEnabled = settings.SoundFxEnabled,
                SoundBgmEnabled = settings.SoundBgmEnabled,
                Sound3DEnabled = settings.Sound3DEnabled,
                FpsLimit = settings.FpsLimit
            };
        }
    }

    private sealed class FakeSignInUseCase : ISignInUseCase
    {
        public Task<ApplicationResult<AuthResult>> ExecuteAsync(SignInRequest request, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ApplicationResult<AuthResult>.Fail("Auth.InvalidCredentials", "Invalid credentials."));
        }
    }

    private sealed class FakeAutoSignInUseCase : IAutoSignInUseCase
    {
        private readonly ApplicationResult<AuthResult> _result;

        public FakeAutoSignInUseCase()
            : this(ApplicationResult<AuthResult>.Fail("Auth.AutoLoginDisabled", "Auto-login disabled."))
        {
        }

        public FakeAutoSignInUseCase(ApplicationResult<AuthResult> result)
        {
            _result = result;
        }

        public bool ExecuteCalled { get; private set; }
        public string? AccountId { get; private set; }

        public Task<ApplicationResult<AuthResult>> ExecuteAsync(string? accountId = null, CancellationToken cancellationToken = default)
        {
            ExecuteCalled = true;
            AccountId = accountId;
            return Task.FromResult(_result);
        }
    }

    private sealed class ThrowingAutoSignInUseCase : IAutoSignInUseCase
    {
        public bool ExecuteCalled { get; private set; }

        public Task<ApplicationResult<AuthResult>> ExecuteAsync(string? accountId = null, CancellationToken cancellationToken = default)
        {
            ExecuteCalled = true;
            throw new InvalidOperationException("Auto sign-in should not run when an authenticated session exists.");
        }
    }

    private sealed class FakeSignOutUseCase : ISignOutUseCase
    {
        public bool ExecuteCalled { get; private set; }

        public void Execute()
        {
            ExecuteCalled = true;
        }
    }

    private sealed class FakeHeartbeatClient : IHeartbeatClient
    {
        public bool IsRunning { get; private set; }
        public string? LastStartedToken { get; private set; }
        private event EventHandler<string>? SessionInvalidatedHandlers;
        public event EventHandler<string>? SessionInvalidated
        {
            add => SessionInvalidatedHandlers += value;
            remove => SessionInvalidatedHandlers -= value;
        }
        public Task<bool> PulseAsync(string token, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public void Start(string token)
        {
            LastStartedToken = token;
            IsRunning = true;
        }
        public void Stop() => IsRunning = false;
        public void RaiseSessionInvalidated(string message) => SessionInvalidatedHandlers?.Invoke(this, message);
    }

    private sealed class ImmediateUiDispatcher : IUiDispatcher
    {
        public void Invoke(Action action) => action();
    }

    private sealed class RecordingUiDispatcher : IUiDispatcher
    {
        public int InvokeCount { get; private set; }

        public void Invoke(Action action)
        {
            InvokeCount++;
            action();
        }
    }

    private sealed class FakePlayGameUseCase : IPlayGameUseCase
    {
        private readonly GameInfo _gameInfo;
        private readonly FakeGameService? _gameService;

        public FakePlayGameUseCase(GameInfo gameInfo, FakeGameService? gameService = null)
        {
            _gameInfo = gameInfo;
            _gameService = gameService;
        }

        public bool ExecuteCalled { get; private set; }
        public string? Token { get; private set; }
        public string? AccountName { get; private set; }
        public string? AccountId { get; private set; }
        public long? AccountNumericId { get; private set; }

        public Task<ApplicationResult<PlayGameResult>> ExecuteAsync(
            string? token = null,
            string? accountName = null,
            string? accountId = null,
            long? accountNumericId = null,
            CancellationToken cancellationToken = default)
        {
            ExecuteCalled = true;
            Token = token;
            AccountName = accountName;
            AccountId = accountId;
            AccountNumericId = accountNumericId;
            _gameInfo.State = GameState.Running;
            _gameService?.MarkAccountRunning(accountId);
            return Task.FromResult(ApplicationResult<PlayGameResult>.Ok(new PlayGameResult(_gameInfo, null)));
        }
    }

    private sealed class FailingPlayGameUseCase : IPlayGameUseCase
    {
        private readonly string _code;
        private readonly string _message;

        public FailingPlayGameUseCase(string code, string message)
        {
            _code = code;
            _message = message;
        }

        public Task<ApplicationResult<PlayGameResult>> ExecuteAsync(
            string? token = null,
            string? accountName = null,
            string? accountId = null,
            long? accountNumericId = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ApplicationResult<PlayGameResult>.Fail(_code, _message));
        }
    }

    private sealed class AutoUpdatePlayGameUseCase : IPlayGameUseCase
    {
        private readonly GameInfo _gameInfo;

        public AutoUpdatePlayGameUseCase(GameInfo gameInfo)
        {
            _gameInfo = gameInfo;
        }

        public bool ExecuteCalled { get; private set; }

        public Task<ApplicationResult<PlayGameResult>> ExecuteAsync(
            string? token = null,
            string? accountName = null,
            string? accountId = null,
            long? accountNumericId = null,
            CancellationToken cancellationToken = default)
        {
            ExecuteCalled = true;
            _gameInfo.State = GameState.Ready;
            return Task.FromResult(ApplicationResult<PlayGameResult>.Ok(new PlayGameResult(_gameInfo, null)));
        }
    }

    private sealed class FakeCreateLinkedAccountUseCase : ICreateLinkedAccountUseCase
    {
        private readonly AuthResult _result;
        private readonly Queue<ApplicationResult<AuthResult>> _executeResults = new();
        private readonly Exception? _exception;
        private readonly FakeSettingsRepository? _settings;

        public FakeCreateLinkedAccountUseCase()
            : this(AuthResult.Successful("linked-token", "Second", 2).WithAccountSlotId("account:2"))
        {
        }

        public FakeCreateLinkedAccountUseCase(AuthResult result)
        {
            _result = result;
        }

        public FakeCreateLinkedAccountUseCase(AuthResult result, FakeSettingsRepository settings)
        {
            _result = result;
            _settings = settings;
        }

        public FakeCreateLinkedAccountUseCase(params ApplicationResult<AuthResult>[] executeResults)
            : this(AuthResult.Successful("linked-token", "Second", 2).WithAccountSlotId("account:2"))
        {
            foreach (var result in executeResults)
                _executeResults.Enqueue(result);
        }

        public FakeCreateLinkedAccountUseCase(Exception exception)
            : this(AuthResult.Successful("linked-token", "Second", 2).WithAccountSlotId("account:2"))
        {
            _exception = exception;
        }

        public bool ExecuteCalled { get; private set; }
        public int ExecuteCallCount { get; private set; }
        public string? OwnerToken { get; private set; }
        public List<string> OwnerTokens { get; } = new();
        public long? OwnerAccountId { get; private set; }
        public string? Username { get; private set; }
        public bool SyncExistingCalled { get; private set; }
        public string? SyncOwnerToken { get; private set; }
        public long? SyncOwnerAccountId { get; private set; }

        public Task<ApplicationResult<AuthResult>> ExecuteAsync(
            string ownerToken,
            long ownerAccountId,
            string username,
            CancellationToken cancellationToken = default)
        {
            ExecuteCalled = true;
            ExecuteCallCount++;
            OwnerToken = ownerToken;
            OwnerTokens.Add(ownerToken);
            OwnerAccountId = ownerAccountId;
            Username = username;
            if (_exception is not null)
                throw _exception;

            if (_executeResults.Count != 0)
                return Task.FromResult(_executeResults.Dequeue());

            return Task.FromResult(ApplicationResult<AuthResult>.Ok(_result));
        }

        public Task<ApplicationResult<AuthResult>> SyncExistingAsync(
            string ownerToken,
            long ownerAccountId,
            CancellationToken cancellationToken = default)
        {
            SyncExistingCalled = true;
            SyncOwnerToken = ownerToken;
            SyncOwnerAccountId = ownerAccountId;
            if (_exception is not null)
                throw _exception;

            if (_settings is not null)
            {
                _settings.Current.SavedAccounts.RemoveAll(account =>
                    account.Id == _result.AccountSlotId ||
                    account.AccountId == _result.AccountId ||
                    (account.IsLinkedAccount && account.LinkedOwnerAccountId == ownerAccountId));
                _settings.Current.SavedAccounts.Add(LauncherAccountProfile.FromCredentials(
                    _result.AccountSlotId ?? LauncherAccountProfile.CreateStableId(_result.AccountId, _result.AccountName ?? "linked"),
                    _result.AccountName ?? "linked",
                    _result.AccountName ?? "linked",
                    _result.AccountId,
                    isLinkedAccount: true,
                    linkedOwnerAccountId: ownerAccountId));
            }

            return Task.FromResult(ApplicationResult<AuthResult>.Ok(_result));
        }
    }

    private sealed class BlockingSyncLinkedAccountUseCase : ICreateLinkedAccountUseCase
    {
        private readonly TaskCompletionSource<ApplicationResult<AuthResult>> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool SyncExistingCalled { get; private set; }

        public Task<ApplicationResult<AuthResult>> ExecuteAsync(
            string ownerToken,
            long ownerAccountId,
            string username,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ApplicationResult<AuthResult>.Fail(
                "Auth.LinkedAccountUnavailable",
                "Linked account unavailable."));
        }

        public Task<ApplicationResult<AuthResult>> SyncExistingAsync(
            string ownerToken,
            long ownerAccountId,
            CancellationToken cancellationToken = default)
        {
            SyncExistingCalled = true;
            Started.TrySetResult();
            return _completion.Task;
        }

        public void Complete()
        {
            _completion.TrySetResult(ApplicationResult<AuthResult>.Fail(
                "Auth.LinkedAccountUnavailable",
                "Linked account unavailable."));
        }
    }

    private sealed class FakeUserDialogService : IUserDialogService
    {
        private readonly string? _response;

        public FakeUserDialogService(string? response)
        {
            _response = response;
        }

        public string? InitialValue { get; private set; }
        public string? WarningTitle { get; private set; }
        public string? WarningMessage { get; private set; }

        public void ShowInformation(string title, string message)
        {
        }

        public void ShowWarning(string title, string message)
        {
            WarningTitle = title;
            WarningMessage = message;
        }

        public string? PromptText(string title, string message, string initialValue)
        {
            InitialValue = initialValue;
            return _response;
        }
    }

    private sealed class FakeInitializeHomeUseCase : IInitializeHomeUseCase
    {
        private readonly GameInfo _gameInfo;

        public FakeInitializeHomeUseCase(GameInfo gameInfo)
        {
            _gameInfo = gameInfo;
        }

        public Task<ApplicationResult<GameInfo>> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ApplicationResult<GameInfo>.Ok(_gameInfo));
        }
    }

    private sealed class BlockingInitializeHomeUseCase : IInitializeHomeUseCase
    {
        private readonly GameInfo _gameInfo;
        private readonly TaskCompletionSource<ApplicationResult<GameInfo>> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public BlockingInitializeHomeUseCase(GameInfo gameInfo)
        {
            _gameInfo = gameInfo;
        }

        public TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ApplicationResult<GameInfo>> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            return _completion.Task;
        }

        public void Complete()
        {
            _completion.TrySetResult(ApplicationResult<GameInfo>.Ok(_gameInfo));
        }
    }

    private sealed class FailingInitializeHomeUseCase : IInitializeHomeUseCase
    {
        public Task<ApplicationResult<GameInfo>> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(
                ApplicationResult<GameInfo>.Fail("Game.InitializationFailed", "Initialization failed."));
        }
    }

    private sealed class FakeLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = new("en");
        public IReadOnlyList<CultureInfo> AvailableLanguages { get; } = [new("en")];
        public string this[string key] => GetString(key);
        public event EventHandler? LanguageChanged;

        public void SetLanguage(string cultureCode)
        {
            CurrentCulture = new CultureInfo(cultureCode);
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }

        public string GetString(string key)
        {
            return key switch
            {
                "Home.Install" => "Install",
                "Home.Update" => "Update",
                "Home.Downloading" => "Downloading",
                "Home.Installing" => "Installing",
                "Home.Play" => "Play",
                "Home.Running" => "Running...",
                "Home.CreateSecondAccount" => "Create second account",
                "Home.PlayLinkedAccount" => "Play second account",
                "Home.CreateSecondAccountTitle" => "Create second account",
                "Home.CreateSecondAccountPrompt" => "Choose the username for your second account.",
                "Main.AccountAdd" => "Add account",
                "Home.Repairing" => "Repairing",
                "Home.Repair" => "Repair",
                "Login.LoggingIn" => "Logging in...",
                "Login.Login" => "Login",
                "Login.InvalidCredentials" => "Invalid credentials.",
                "Login.ConnectionError" => "Connection error.",
                "Login.SessionExpired" => "Session expired.",
                "Error.TryAgainLater" => "Please try again later",
                "Download.Calculating" => "Calculating...",
                "Download.Finalizing" => "Finalizing...",
                "Common.None" => "None",
                _ => $"[{key}]"
            };
        }

        public string GetString(string key, params object[] args)
        {
            return string.Format(GetString(key), args);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!condition())
        {
            cts.Token.ThrowIfCancellationRequested();
            await Task.Delay(10, cts.Token);
        }
    }
}
