using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Domain.Accounts;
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
            new FakeTokenValidator(),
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
        var useCase = new AutoSignInUseCase(credentials, gateway, new FakeTokenValidator(), settings);

        var result = await useCase.ExecuteAsync("account:2", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("second", gateway.Username);
        Assert.Equal("secret-2", gateway.Password);
        Assert.Equal("account:2", result.Value.AccountSlotId);
        Assert.Equal("Second", settings.Current.LastUsername);
    }

    [Fact]
    public async Task AutoSignInUsesSavedCredentialsWhenLegacyAutoLoginFlagIsDisabled()
    {
        var settings = new FakeSettingsRepository();
        settings.Current.AutoLoginEnabled = false;
        settings.Current.SelectedAccountId = "account:2";
        var credentials = new FakeCredentialStore(
            new SavedCredentials("account:2", "second", "secret-2", "Second", 2));
        var gateway = new FakeAuthGateway();
        var useCase = new AutoSignInUseCase(credentials, gateway, new FakeTokenValidator(), settings);

        var result = await useCase.ExecuteAsync(cancellationToken: CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("second", gateway.Username);
        Assert.Equal("secret-2", gateway.Password);
        Assert.Equal("account:2", result.Value.AccountSlotId);
        Assert.True(settings.Current.AutoLoginEnabled);
    }

    [Fact]
    public async Task AutoSignInRejectsExpiredToken()
    {
        var settings = new FakeSettingsRepository();
        settings.Current.AutoLoginEnabled = true;
        settings.Current.SelectedAccountId = "account:2";
        var credentials = new FakeCredentialStore(
            new SavedCredentials("account:2", "second", "secret-2", "Second", 2));
        var useCase = new AutoSignInUseCase(
            credentials,
            new FakeAuthGateway(AuthResult.Successful("expired-token", "Second", 2)),
            new FakeTokenValidator(isExpired: true),
            settings);

        var result = await useCase.ExecuteAsync(cancellationToken: CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Auth.SessionExpired", result.Error?.Code);
        Assert.Null(settings.Current.LastUsername);
    }

    [Fact]
    public async Task AutoSignInPreservesLinkedProfileOwnershipForSelectedLinkedAccount()
    {
        var settings = new FakeSettingsRepository();
        settings.Current.AutoLoginEnabled = true;
        settings.Current.SelectedAccountId = "account:8";
        settings.Current.SavedAccounts.Add(LauncherAccountProfile.FromCredentials(
            "account:8",
            "admin_2",
            "admin_2",
            8,
            isLinkedAccount: true,
            linkedOwnerAccountId: 7));
        var credentials = new FakeCredentialStore(
            new SavedCredentials("account:8", "admin_2", "secret-2", "admin_2", 8));
        var useCase = new AutoSignInUseCase(
            credentials,
            new FakeAuthGateway(AuthResult.Successful("token", "admin_2", 8)),
            new FakeTokenValidator(),
            settings);

        var result = await useCase.ExecuteAsync(cancellationToken: CancellationToken.None);

        Assert.True(result.Success);
        var account = Assert.Single(settings.Current.SavedAccounts);
        Assert.Equal("account:8", account.Id);
        Assert.True(account.IsLinkedAccount);
        Assert.Equal(7, account.LinkedOwnerAccountId);
    }

    private sealed class FakeAuthGateway : IAuthGateway
    {
        public string? Username { get; private set; }
        public string? Password { get; private set; }
        private readonly AuthResult _result;

        public FakeAuthGateway()
            : this(AuthResult.Successful("token", "Second", 2))
        {
        }

        public FakeAuthGateway(AuthResult result)
        {
            _result = result;
        }

        public Task<AuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken)
        {
            Username = username;
            Password = password;
            return Task.FromResult(_result);
        }
    }

    private sealed class FakeTokenValidator : IAuthTokenValidator
    {
        private readonly bool _isExpired;

        public FakeTokenValidator(bool isExpired = false)
        {
            _isExpired = isExpired;
        }

        public bool IsExpired(string? token)
        {
            return _isExpired;
        }

        public bool ShouldRefresh(string? token)
        {
            return false;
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
