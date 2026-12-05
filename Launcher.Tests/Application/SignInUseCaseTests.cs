using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Domain.Accounts;
using Launcher.Domain.Settings;

namespace Launcher.Tests.Application;

public sealed class SignInUseCaseTests
{
    [Fact]
    public async Task SignInRejectsBlankUsername()
    {
        var useCase = new SignInUseCase(
            new FakeAuthGateway(),
            new FakeCredentialStore(),
            new FakeSettingsRepository());

        var result = await useCase.ExecuteAsync(new SignInRequest("", "secret", false, false));

        Assert.False(result.Success);
        Assert.Equal("Auth.InvalidCredentials", result.Error?.Code);
    }

    [Fact]
    public async Task SignInSavesCredentialsWhenRememberMeIsEnabled()
    {
        var credentials = new FakeCredentialStore();
        var settings = new FakeSettingsRepository();
        var useCase = new SignInUseCase(
            new FakeAuthGateway(AuthResult.Successful("token", "Erwann", 42)),
            credentials,
            settings);

        var result = await useCase.ExecuteAsync(new SignInRequest("erwann", "secret", true, true));

        Assert.True(result.Success);
        Assert.Equal("Erwann", result.Value.AccountName);
        Assert.NotNull(credentials.Saved);
        Assert.Equal("account:42", credentials.Saved.Value.Credentials.AccountId);
        Assert.Equal("erwann", credentials.Saved.Value.Credentials.Username);
        Assert.Equal("secret", credentials.Saved.Value.Credentials.Password);
        Assert.Equal("Erwann", credentials.Saved.Value.Credentials.DisplayName);
        Assert.True(credentials.Saved.Value.EnableAutoLogin);
        Assert.Equal("Erwann", settings.Current.LastUsername);
        Assert.Equal("account:42", settings.Current.SelectedAccountId);
        var account = Assert.Single(settings.Current.SavedAccounts);
        Assert.Equal("account:42", account.Id);
        Assert.Equal("Erwann", account.DisplayName);
        Assert.True(settings.Current.AutoLoginEnabled);
    }

    [Fact]
    public async Task SignInDoesNotMutateSettingsWhenCredentialSaveFails()
    {
        var settings = new FakeSettingsRepository();
        var useCase = new SignInUseCase(
            new FakeAuthGateway(AuthResult.Successful("token", "Erwann", 42)),
            new ThrowingCredentialStore(),
            settings);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => useCase.ExecuteAsync(new SignInRequest("erwann", "secret", true, true)));

        Assert.Null(settings.Current.LastUsername);
        Assert.False(settings.Current.AutoLoginEnabled);
    }

    [Fact]
    public async Task SignInKeepsOnlyOneSavedProfileForSameAccount()
    {
        var settings = new FakeSettingsRepository();
        settings.Current.SavedAccounts.Add(LauncherAccountProfile.FromCredentials(
            "account:42",
            "old-user",
            "Old",
            42));
        settings.Current.SavedAccounts.Add(LauncherAccountProfile.FromCredentials(
            "account:42",
            "duplicate-user",
            "Duplicate",
            42));

        var useCase = new SignInUseCase(
            new FakeAuthGateway(AuthResult.Successful("token", "Erwann", 42)),
            new FakeCredentialStore(),
            settings);

        var result = await useCase.ExecuteAsync(new SignInRequest("erwann", "secret", true, false));

        Assert.True(result.Success);
        var account = Assert.Single(settings.Current.SavedAccounts);
        Assert.Equal("account:42", account.Id);
        Assert.Equal("erwann", account.Username);
        Assert.Equal("Erwann", account.DisplayName);
    }

    [Fact]
    public async Task SignInPreservesLinkedProfileOwnershipForExistingLinkedAccount()
    {
        var settings = new FakeSettingsRepository();
        settings.Current.SavedAccounts.Add(LauncherAccountProfile.FromCredentials(
            "account:8",
            "admin_2",
            "admin_2",
            8,
            isLinkedAccount: true,
            linkedOwnerAccountId: 7));

        var useCase = new SignInUseCase(
            new FakeAuthGateway(AuthResult.Successful("token", "admin_2", 8)),
            new FakeCredentialStore(),
            settings);

        var result = await useCase.ExecuteAsync(new SignInRequest("admin_2", "secret", true, false));

        Assert.True(result.Success);
        var account = Assert.Single(settings.Current.SavedAccounts);
        Assert.Equal("account:8", account.Id);
        Assert.True(account.IsLinkedAccount);
        Assert.Equal(7, account.LinkedOwnerAccountId);
    }

    [Fact]
    public async Task UnrememberedLoginPreservesOtherSavedAccounts()
    {
        var credentials = new FakeCredentialStore();
        await credentials.SaveAsync("first", "fixture", true, CancellationToken.None);
        var settings = new FakeSettingsRepository();
        settings.Current.SavedAccounts.Add(LauncherAccountProfile.FromCredentials("username:first", "first", "First", null));
        var signIn = new SignInUseCase(new FakeAuthGateway(AuthResult.Successful("session", "Second", 2)), credentials, settings);

        var result = await signIn.ExecuteAsync(new SignInRequest("second", "fixture", false, false));

        Assert.True(result.Success);
        Assert.Equal("first", credentials.Saved?.Credentials.Username);
        Assert.Equal("username:first", Assert.Single(settings.Current.SavedAccounts).Id);
    }

    private sealed class FakeAuthGateway : IAuthGateway
    {
        private readonly AuthResult _result;

        public FakeAuthGateway()
            : this(AuthResult.Failed("Auth.Failed", "Authentication failed."))
        {
        }

        public FakeAuthGateway(AuthResult result)
        {
            _result = result;
        }

        public Task<AuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken)
        {
            return Task.FromResult(_result);
        }
    }

    private sealed class FakeCredentialStore : ICredentialStore
    {
        public (SavedCredentials Credentials, bool EnableAutoLogin)? Saved { get; private set; }

        public bool HasSavedCredentials => Saved is not null;

        public Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(Saved?.Credentials);
        }

        public Task SaveAsync(string username, string password, bool enableAutoLogin, CancellationToken cancellationToken)
        {
            Saved = (new SavedCredentials(username, password), enableAutoLogin);
            return Task.CompletedTask;
        }

        public Task SaveAsync(SavedCredentials credentials, bool enableAutoLogin, CancellationToken cancellationToken)
        {
            Saved = (credentials, enableAutoLogin);
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken)
        {
            Saved = null;
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingCredentialStore : ICredentialStore
    {
        public bool HasSavedCredentials => false;

        public Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<SavedCredentials?>(null);
        }

        public Task SaveAsync(string username, string password, bool enableAutoLogin, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Credential persistence failed.");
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
