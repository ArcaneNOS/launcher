using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Application.Game;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;
using Launcher.Domain.Settings;

namespace Launcher.Tests.Application;

public sealed class GameUseCaseTests
{
    [Fact]
    public async Task PlayGameInstallsWhenGameIsNotInstalled()
    {
        var gameService = new FakeGameService(GameState.NotInstalled);
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: false),
            new FakeCredentialStore(null),
            new FakeAuthGateway(AuthResult.Successful("token", "Erwann", 42)),
            new FakeHeartbeatClient());

        var result = await useCase.ExecuteAsync(null, null, cancellationToken: CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(gameService.GameInfo, result.Value.GameInfo);
        Assert.True(gameService.InstallCalled);
    }

    [Fact]
    public async Task InitializeHomePreservesInProgressDownloadInsteadOfRestoringCachedState()
    {
        // Repro: the player presses Download before home initialization finishes. The download
        // is already running (state Downloading, lock held) when the use case runs. Restoring the
        // cached "NotInstalled" here would strand a dead Install button over a live download.
        var gameService = new FakeGameService(GameState.Downloading);
        var settings = new LauncherSettings
        {
            CachedGameState = GameState.NotInstalled,
            CachedInstalledVersion = string.Empty,
            InstallPath = @"C:\Arcane"
        };
        var useCase = new InitializeHomeUseCase(new FakeSettingsRepository(settings), gameService);

        var result = await useCase.ExecuteAsync(CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(GameState.Downloading, gameService.GameInfo.State);
    }

    [Fact]
    public async Task InitializeHomeRestoresCachedStateWhenNoFileOperationIsRunning()
    {
        var gameService = new FakeGameService(GameState.NotInstalled);
        var settings = new LauncherSettings
        {
            CachedGameState = GameState.Ready,
            CachedInstalledVersion = "1.2.3",
            InstallPath = @"C:\Arcane"
        };
        var useCase = new InitializeHomeUseCase(new FakeSettingsRepository(settings), gameService);

        var result = await useCase.ExecuteAsync(CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("1.2.3", gameService.GameInfo.InstalledVersion);
        Assert.Equal(@"C:\Arcane", gameService.GameInfo.InstallPath);
        Assert.True(gameService.CheckForUpdatesCalled);
    }

    [Fact]
    public async Task PlayGameRefreshesExpiredTokenBeforeLaunch()
    {
        var gameService = new FakeGameService(GameState.Ready);
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: true),
            new FakeCredentialStore(new SavedCredentials("erwann", "secret")),
            new FakeAuthGateway(AuthResult.Successful("fresh-token", "ArcaneUser", 42)),
            new FakeHeartbeatClient());

        var result = await useCase.ExecuteAsync("expired-token", "old-user", cancellationToken: CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("fresh-token", gameService.LaunchedToken);
        Assert.Equal("ArcaneUser", gameService.LaunchedAccountName);
        Assert.Equal("account:42", gameService.LaunchedAccountId);
        Assert.Equal("fresh-token", result.Value.RefreshedAuthentication?.Token);
        Assert.Equal("ArcaneUser", result.Value.RefreshedAuthentication?.AccountName);
    }

    [Fact]
    public async Task PlayGameRefreshesRefreshRecommendedTokenWhenSavedCredentialsExist()
    {
        var gameService = new FakeGameService(GameState.Ready);
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: false, shouldRefresh: true),
            new FakeCredentialStore(new SavedCredentials("erwann", "secret")),
            new FakeAuthGateway(AuthResult.Successful("fresh-token", "ArcaneUser", 42)),
            new FakeHeartbeatClient());

        var result = await useCase.ExecuteAsync("old-token", "old-user", cancellationToken: CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("fresh-token", gameService.LaunchedToken);
        Assert.Equal("fresh-token", result.Value.RefreshedAuthentication?.Token);
    }

    [Fact]
    public async Task PlayGameReauthenticatesAndRetriesWhenHeartbeatRejectsSavedSession()
    {
        var gameService = new FakeGameService(GameState.Ready);
        var heartbeatClient = new FakeHeartbeatClient(pulseResults: [false, true]);
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: false),
            new FakeCredentialStore(new SavedCredentials(
                "account:42",
                "erwann",
                "secret",
                "Erwann",
                42)),
            new FakeAuthGateway(AuthResult.Successful("fresh-token", "ArcaneUser", 42).WithAccountSlotId("account:42")),
            heartbeatClient);

        var result = await useCase.ExecuteAsync(
            "server-rejected-token",
            "old-user",
            "account:42",
            42,
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(["server-rejected-token", "fresh-token"], heartbeatClient.PulsedTokens);
        Assert.Equal("fresh-token", heartbeatClient.StartedToken);
        Assert.Equal("fresh-token", gameService.LaunchedToken);
        Assert.Equal("ArcaneUser", gameService.LaunchedAccountName);
        Assert.Equal("account:42", gameService.LaunchedAccountId);
        Assert.Equal("fresh-token", result.Value.RefreshedAuthentication?.Token);
    }

    [Fact]
    public async Task PlayGameKeepsRefreshRecommendedTokenWhenNoSavedCredentialsExist()
    {
        var gameService = new FakeGameService(GameState.Ready);
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: false, shouldRefresh: true),
            new FakeCredentialStore(null),
            new FakeAuthGateway(AuthResult.Failed("Auth.Failed", "Authentication failed.")),
            new FakeHeartbeatClient());

        var result = await useCase.ExecuteAsync("old-token", "old-user", cancellationToken: CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("old-token", gameService.LaunchedToken);
        Assert.Null(result.Value.RefreshedAuthentication);
    }

    [Fact]
    public async Task PlayGameFailsWhenReadyTokenExpiredAndNoSavedCredentialsExist()
    {
        var gameService = new FakeGameService(GameState.Ready);
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: true),
            new FakeCredentialStore(null),
            new FakeAuthGateway(AuthResult.Successful("fresh-token", "ArcaneUser", 42)),
            new FakeHeartbeatClient());

        var result = await useCase.ExecuteAsync("expired-token", "old-user", cancellationToken: CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Auth.SessionExpired", result.Error?.Code);
        Assert.Null(gameService.LaunchedToken);
    }

    [Fact]
    public async Task PlayGameLaunchesSecondAccountWhenGameIsAlreadyRunningAndCapacityRemains()
    {
        var gameService = new FakeGameService(GameState.Running)
        {
            RunningInstanceCount = 1,
            MaxRunningInstances = 2
        };
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: false),
            new FakeCredentialStore(null),
            new FakeAuthGateway(AuthResult.Successful("token", "Second", 2)),
            new FakeHeartbeatClient());

        var result = await useCase.ExecuteAsync("token", "Second", "account:2", 2, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("token", gameService.LaunchedToken);
        Assert.Equal("Second", gameService.LaunchedAccountName);
        Assert.Equal("account:2", gameService.LaunchedAccountId);
    }

    [Fact]
    public async Task PlayGameRefreshesLinkedCredentialsAndPulsesHeartbeatBeforeLaunch()
    {
        var order = new List<string>();
        var gameService = new FakeGameService(GameState.Running)
        {
            RunningInstanceCount = 1,
            MaxRunningInstances = 2,
            LaunchCallback = () => order.Add("launch")
        };
        var heartbeatClient = new FakeHeartbeatClient(
            pulseCallback: () => order.Add("pulse"),
            startCallback: () => order.Add("start"));
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: true),
            new FakeCredentialStore(new SavedCredentials(
                "account:8",
                "admin_2",
                "generated-password",
                "admin_2",
                8)),
            new FakeAuthGateway(AuthResult.Successful("fresh-linked-token", "admin_2", 8).WithAccountSlotId("account:8")),
            heartbeatClient);

        var result = await useCase.ExecuteAsync(null, "admin_2", "account:8", 8, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("fresh-linked-token", gameService.LaunchedToken);
        Assert.Equal("fresh-linked-token", heartbeatClient.PulsedToken);
        Assert.Equal("fresh-linked-token", heartbeatClient.StartedToken);
        Assert.Equal(["pulse", "start", "launch"], order);
    }

    [Fact]
    public async Task PlayGameFailsWhenGameIsRunningAndInstanceLimitIsReached()
    {
        var gameService = new FakeGameService(GameState.Running)
        {
            RunningInstanceCount = 2,
            MaxRunningInstances = 2
        };
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: false),
            new FakeCredentialStore(null),
            new FakeAuthGateway(AuthResult.Successful("token", "Second", 2)),
            new FakeHeartbeatClient());

        var result = await useCase.ExecuteAsync("token", "Second", "account:2", 2, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Game.InstanceLimitReached", result.Error?.Code);
        Assert.Null(gameService.LaunchedToken);
    }

    [Fact]
    public async Task PlayChecksForUpdatesAndAppliesUpdateInsteadOfLaunchingWhenAvailable()
    {
        var gameService = new FakeGameService(GameState.Ready)
        {
            RunningInstanceCount = 0,
            UpdateAvailableResult = true
        };
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: false),
            new FakeCredentialStore(null),
            new FakeAuthGateway(AuthResult.Successful("token", "Erwann", 42)),
            new FakeHeartbeatClient());

        var result = await useCase.ExecuteAsync("token", "Erwann", "account:42", 42, CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(gameService.CheckForUpdatesCalled);
        Assert.True(gameService.UpdateCalled);
        Assert.Null(gameService.LaunchedToken);
    }

    [Fact]
    public async Task PlayChecksForUpdatesThenLaunchesWhenUpToDate()
    {
        var gameService = new FakeGameService(GameState.Ready)
        {
            RunningInstanceCount = 0,
            UpdateAvailableResult = false
        };
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: false),
            new FakeCredentialStore(null),
            new FakeAuthGateway(AuthResult.Successful("token", "Erwann", 42)),
            new FakeHeartbeatClient());

        var result = await useCase.ExecuteAsync("token", "Erwann", "account:42", 42, CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(gameService.CheckForUpdatesCalled);
        Assert.False(gameService.UpdateCalled);
        Assert.Equal("token", gameService.LaunchedToken);
    }

    [Fact]
    public async Task SecondAccountLaunchSkipsUpdateCheckWhileAnInstanceIsRunning()
    {
        var gameService = new FakeGameService(GameState.Running)
        {
            RunningInstanceCount = 1,
            MaxRunningInstances = 2,
            UpdateAvailableResult = true
        };
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: false),
            new FakeCredentialStore(null),
            new FakeAuthGateway(AuthResult.Successful("token", "Second", 2)),
            new FakeHeartbeatClient());

        var result = await useCase.ExecuteAsync("token", "Second", "account:2", 2, CancellationToken.None);

        Assert.True(result.Success);
        Assert.False(gameService.CheckForUpdatesCalled);
        Assert.False(gameService.UpdateCalled);
        Assert.Equal("token", gameService.LaunchedToken);
    }

    private sealed class FakeGameService : IGameService
    {
        public FakeGameService(GameState state)
        {
            GameInfo.State = state;
        }

        public GameInfo GameInfo { get; } = new();
        public bool InstallCalled { get; private set; }
        public bool UpdateCalled { get; private set; }
        public bool CheckForUpdatesCalled { get; private set; }
        public bool UpdateAvailableResult { get; set; }
        public string? LaunchedAccountName { get; private set; }
        public string? LaunchedAccountId { get; private set; }
        public string? LaunchedToken { get; private set; }
        public Action? LaunchCallback { get; set; }
        public int RunningInstanceCount { get; set; }
        public int MaxRunningInstances { get; set; } = 2;
        public bool IsAccountRunning(string? accountId) => false;
        public event EventHandler<GameState>? GameStateChanged
        {
            add { }
            remove { }
        }
        public Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
        {
            CheckForUpdatesCalled = true;
            // Mirror the real service: an in-progress file operation is left untouched.
            if (GameInfo.State is GameState.Downloading or GameState.Installing or GameState.Repairing)
                return Task.FromResult(false);

            GameInfo.State = UpdateAvailableResult ? GameState.UpdateAvailable : GameState.Ready;
            return Task.FromResult(UpdateAvailableResult);
        }
        public Task InstallGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            InstallCalled = true;
            return Task.CompletedTask;
        }
        public Task UpdateGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            UpdateCalled = true;
            return Task.CompletedTask;
        }
        public Task<bool> VerifyIntegrityAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task RepairGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LaunchGameAsync(string? token = null, string? accountName = null, string? accountId = null, long? accountNumericId = null)
        {
            LaunchedToken = token;
            LaunchedAccountName = accountName;
            LaunchedAccountId = accountId;
            LaunchCallback?.Invoke();
            return Task.CompletedTask;
        }
        public Task UninstallGameAsync() => Task.CompletedTask;
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        private LauncherSettings _settings;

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
            _settings = settings;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTokenValidator : IAuthTokenValidator
    {
        private readonly bool _isExpired;
        private readonly bool _shouldRefresh;

        public FakeTokenValidator(bool isExpired, bool shouldRefresh = false)
        {
            _isExpired = isExpired;
            _shouldRefresh = shouldRefresh;
        }

        public bool IsExpired(string? token)
        {
            return _isExpired;
        }

        public bool ShouldRefresh(string? token)
        {
            return _shouldRefresh;
        }
    }

    private sealed class FakeCredentialStore : ICredentialStore
    {
        private readonly SavedCredentials? _credentials;

        public FakeCredentialStore(SavedCredentials? credentials)
        {
            _credentials = credentials;
        }

        public bool HasSavedCredentials => _credentials is not null;

        public Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(_credentials);
        }

        public Task SaveAsync(string username, string password, bool enableAutoLogin, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task ClearAsync(CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class FakeAuthGateway : IAuthGateway
    {
        private readonly AuthResult _result;

        public FakeAuthGateway(AuthResult result)
        {
            _result = result;
        }

        public Task<AuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken)
        {
            return Task.FromResult(_result);
        }
    }

    private sealed class FakeHeartbeatClient : IHeartbeatClient
    {
        private readonly Action? _pulseCallback;
        private readonly Action? _startCallback;
        private readonly Queue<bool> _pulseResults;

        public FakeHeartbeatClient(
            Action? pulseCallback = null,
            Action? startCallback = null,
            IEnumerable<bool>? pulseResults = null)
        {
            _pulseCallback = pulseCallback;
            _startCallback = startCallback;
            _pulseResults = new Queue<bool>(pulseResults ?? [true]);
        }

        public bool IsRunning { get; private set; }
        public string? PulsedToken { get; private set; }
        public List<string> PulsedTokens { get; } = [];
        public string? StartedToken { get; private set; }

        public event EventHandler<string>? SessionInvalidated
        {
            add { }
            remove { }
        }

        public Task<bool> PulseAsync(string token, CancellationToken cancellationToken = default)
        {
            PulsedToken = token;
            PulsedTokens.Add(token);
            _pulseCallback?.Invoke();
            return Task.FromResult(_pulseResults.Count > 0 ? _pulseResults.Dequeue() : true);
        }

        public void Start(string token)
        {
            StartedToken = token;
            IsRunning = true;
            _startCallback?.Invoke();
        }

        public void Stop()
        {
            IsRunning = false;
        }
    }
}
