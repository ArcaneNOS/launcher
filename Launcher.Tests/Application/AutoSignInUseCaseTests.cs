using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Domain.Settings;

namespace Launcher.Tests.Application;

public sealed class AutoSignInUseCaseTests
{
    [Fact]
    public async Task AutoSignInReturnsSkippedWhenAutoLoginDisabled()
    {
        var settings = new FakeSettingsRepository();
        settings.Current.AutoLoginEnabled = false;
        var useCase = new AutoSignInUseCase(
            new FakeCredentialStore(),
            new FakeAuthGateway(),
            settings);

        var result = await useCase.ExecuteAsync();

        Assert.False(result.Success);
        Assert.Equal("Auth.AutoLoginDisabled", result.Error?.Code);
    }

    [Fact]
    public async Task AutoSignInUsesSelectedAccountCredentials()
    {
        var settings = new FakeSettingsRepository();
        settings.Current.AutoLoginEnabled = true;
        settings.Current.SelectedAccountId = "account:2";
        var credentials = new FakeCredentialStore(
            new SavedCredentials("account:2", "second", "secret-2", "Second", 2));
        var gateway = new FakeAuthGateway();
        var useCase = new AutoSignInUseCase(credentials, gateway, settings);

        var result = await useCase.ExecuteAsync("account:2", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("second", gateway.Username);
        Assert.Equal("secret-2", gateway.Password);
        Assert.Equal("account:2", result.Value.AccountSlotId);
        Assert.Equal("Second", settings.Current.LastUsername);
    }

    private sealed class FakeAuthGateway : IAuthGateway
    {
        public string? Username { get; private set; }
        public string? Password { get; private set; }

        public Task<AuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken)
        {
            Username = username;
            Password = password;
            return Task.FromResult(AuthResult.Successful("token", "Second", 2));
        }
    }

    private sealed class FakeCredentialStore : ICredentialStore
    {
        private readonly SavedCredentials? _credentials;

        public FakeCredentialStore()
        {
        }

        public FakeCredentialStore(SavedCredentials credentials)
        {
            _credentials = credentials;
        }

        public bool HasSavedCredentials => _credentials is not null;

        public Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(_credentials);
        }

        public Task<SavedCredentials?> LoadAsync(string? accountId, CancellationToken cancellationToken)
        {
            return Task.FromResult(
                string.Equals(_credentials?.AccountId, accountId, StringComparison.Ordinal)
                    ? _credentials
                    : null);
        }

        public Task SaveAsync(string username, string password, bool enableAutoLogin, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        public LauncherSettings Current { get; } = new();

        public Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(Current);
        }

        public Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
}
