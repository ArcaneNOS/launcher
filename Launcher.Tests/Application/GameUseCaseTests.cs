using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Application.Game;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;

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
            new FakeAuthGateway(AuthResult.Successful("token", "Erwann", 42)));

        var result = await useCase.ExecuteAsync(null, null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(gameService.GameInfo, result.Value.GameInfo);
        Assert.True(gameService.InstallCalled);
    }

    [Fact]
    public async Task PlayGameRefreshesExpiredTokenBeforeLaunch()
    {
        var gameService = new FakeGameService(GameState.Ready);
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: true),
            new FakeCredentialStore(new SavedCredentials("erwann", "secret")),
            new FakeAuthGateway(AuthResult.Successful("fresh-token", "ArcaneUser", 42)));

        var result = await useCase.ExecuteAsync("expired-token", "old-user", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("fresh-token", gameService.LaunchedToken);
        Assert.Equal("ArcaneUser", gameService.LaunchedAccountName);
        Assert.Equal("fresh-token", result.Value.RefreshedAuthentication?.Token);
        Assert.Equal("ArcaneUser", result.Value.RefreshedAuthentication?.AccountName);
    }

    [Fact]
    public async Task PlayGameFailsWhenReadyTokenExpiredAndNoSavedCredentialsExist()
    {
        var gameService = new FakeGameService(GameState.Ready);
        var useCase = new PlayGameUseCase(
            gameService,
            new FakeTokenValidator(isExpired: true),
            new FakeCredentialStore(null),
            new FakeAuthGateway(AuthResult.Successful("fresh-token", "ArcaneUser", 42)));

        var result = await useCase.ExecuteAsync("expired-token", "old-user", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Auth.SessionExpired", result.Error?.Code);
        Assert.Null(gameService.LaunchedToken);
    }

    private sealed class FakeGameService : IGameService
    {
        public FakeGameService(GameState state)
        {
            GameInfo.State = state;
        }

        public GameInfo GameInfo { get; } = new();
        public bool InstallCalled { get; private set; }
        public string? LaunchedAccountName { get; private set; }
        public string? LaunchedToken { get; private set; }
        public event EventHandler<GameState>? GameStateChanged
        {
            add { }
            remove { }
        }
        public Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task InstallGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            InstallCalled = true;
            return Task.CompletedTask;
        }
        public Task UpdateGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> VerifyIntegrityAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task RepairGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LaunchGameAsync(string? token = null, string? accountName = null)
        {
            LaunchedToken = token;
            LaunchedAccountName = accountName;
            return Task.CompletedTask;
        }
        public Task UninstallGameAsync() => Task.CompletedTask;
    }

    private sealed class FakeTokenValidator : IAuthTokenValidator
    {
        private readonly bool _isExpired;

        public FakeTokenValidator(bool isExpired)
        {
            _isExpired = isExpired;
        }

        public bool IsExpired(string? token)
        {
            return _isExpired;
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
}
