using System.Globalization;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Application.Common;
using Launcher.Application.Game;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;
using Launcher.Domain.Manifests;
using Launcher.Domain.News;
using Launcher.Domain.Settings;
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
    public async Task InitializeKeepsHomeHiddenUntilBackgroundNewsCompletes()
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
            new FakeInitializeHomeUseCase(gameService.GameInfo));

        await viewModel.InitializeAsync();

        Assert.True(viewModel.IsNewsLoading);
        Assert.False(viewModel.IsHomeReady);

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

        await WaitUntilAsync(() => !viewModel.IsNewsLoading);
        Assert.True(viewModel.IsHomeReady);
        Assert.Equal("Loaded news", viewModel.LatestNewsTitle);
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
    public void ReadyPlayButtonTextUsesPlayLabel()
    {
        var viewModel = CreateViewModel(new FakeGameService(GameState.Ready));

        viewModel.GameInfo = new GameInfo { State = GameState.Ready };
        viewModel.IsLoggedIn = true;

        Assert.Equal("Play", viewModel.PlayButtonText);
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
            new FakeInitializeHomeUseCase(gameService.GameInfo));
    }

    private sealed class FakeGameService : IGameService
    {
        public FakeGameService(GameState state)
        {
            GameInfo.State = state;
        }

        public GameInfo GameInfo { get; } = new();
        public event EventHandler<GameState>? GameStateChanged
        {
            add { }
            remove { }
        }
        public Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task InstallGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> VerifyIntegrityAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task RepairGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LaunchGameAsync(string? token = null, string? accountName = null) => Task.CompletedTask;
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
                AutoLoginEnabled = settings.AutoLoginEnabled,
                LastUsername = settings.LastUsername,
                AuthServerUrl = settings.AuthServerUrl,
                NewsApiUrl = settings.NewsApiUrl,
                GameLanguage = settings.GameLanguage,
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

        public Task<ApplicationResult<AuthResult>> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            ExecuteCalled = true;
            return Task.FromResult(_result);
        }
    }

    private sealed class ThrowingAutoSignInUseCase : IAutoSignInUseCase
    {
        public bool ExecuteCalled { get; private set; }

        public Task<ApplicationResult<AuthResult>> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            ExecuteCalled = true;
            throw new InvalidOperationException("Auto sign-in should not run when an authenticated session exists.");
        }
    }

    private sealed class FakeSignOutUseCase : ISignOutUseCase
    {
        public void Execute()
        {
        }
    }

    private sealed class FakeHeartbeatClient : IHeartbeatClient
    {
        public bool IsRunning { get; private set; }
        public event EventHandler<string>? SessionInvalidated
        {
            add { }
            remove { }
        }
        public void Start(string token) => IsRunning = true;
        public void Stop() => IsRunning = false;
    }

    private sealed class ImmediateUiDispatcher : IUiDispatcher
    {
        public void Invoke(Action action) => action();
    }

    private sealed class FakePlayGameUseCase : IPlayGameUseCase
    {
        private readonly GameInfo _gameInfo;

        public FakePlayGameUseCase(GameInfo gameInfo)
        {
            _gameInfo = gameInfo;
        }

        public bool ExecuteCalled { get; private set; }

        public Task<ApplicationResult<PlayGameResult>> ExecuteAsync(
            string? token = null,
            string? accountName = null,
            CancellationToken cancellationToken = default)
        {
            ExecuteCalled = true;
            return Task.FromResult(ApplicationResult<PlayGameResult>.Ok(new PlayGameResult(_gameInfo, null)));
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
                "Home.Running" => "Running",
                "Home.Repairing" => "Repairing",
                "Home.Repair" => "Repair",
                "Login.LoggingIn" => "Logging in...",
                "Login.Login" => "Login",
                "Login.InvalidCredentials" => "Invalid credentials.",
                "Login.ConnectionError" => "Connection error.",
                "Login.SessionExpired" => "Session expired.",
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
