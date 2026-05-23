using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Domain.Accounts;
using Launcher.Domain.Settings;

namespace Launcher.Tests.Application;

public sealed class CreateLinkedAccountUseCaseTests
{
    [Fact]
    public async Task CreateLinkedAccountSavesLinkedProfileWithoutSwitchingSelectedAccount()
    {
        var gateway = new FakeAuthGateway(
            LinkedAccountResult.Successful("linked-token", "admin_2", "generated", "admin_2", 8));
        var credentials = new FakeCredentialStore();
        var settings = new FakeSettingsRepository();
        settings.Current.SelectedAccountId = "account:7";
        settings.Current.SavedAccounts.Add(LauncherAccountProfile.FromCredentials(
            "account:7",
            "admin",
            "admin",
            7));

        var useCase = new CreateLinkedAccountUseCase(gateway, credentials, settings);

        var result = await useCase.ExecuteAsync("owner-token", 7, "admin_second", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("linked-token", result.Value.Token);
        Assert.Equal("account:8", result.Value.AccountSlotId);
        Assert.Equal("owner-token", gateway.Token);
        Assert.Equal("admin_second", gateway.Username);
        Assert.NotNull(credentials.Saved);
        Assert.Equal("account:8", credentials.Saved.Value.Credentials.AccountId);
        Assert.Equal("admin_2", credentials.Saved.Value.Credentials.Username);
        Assert.Equal("generated", credentials.Saved.Value.Credentials.Password);
        Assert.False(credentials.Saved.Value.EnableAutoLogin);
        Assert.Equal("account:7", settings.Current.SelectedAccountId);
        var linked = Assert.Single(settings.Current.SavedAccounts, account => account.IsLinkedAccount);
        Assert.Equal(7, linked.LinkedOwnerAccountId);
        Assert.Equal(8, linked.AccountId);
    }

    [Fact]
    public async Task CreateLinkedAccountKeepsOnlyOneLinkedProfileForOwner()
    {
        var gateway = new FakeAuthGateway(
            LinkedAccountResult.Successful("linked-token", "admin_2", "generated", "admin_2", 9));
        var settings = new FakeSettingsRepository();
        settings.Current.SavedAccounts.Add(new LauncherAccountProfile
        {
            Id = "account:8",
            Username = "old-second",
            DisplayName = "old-second",
            AccountId = 8,
            IsLinkedAccount = true,
            LinkedOwnerAccountId = 7
        });

        var useCase = new CreateLinkedAccountUseCase(gateway, new FakeCredentialStore(), settings);

        var result = await useCase.ExecuteAsync("owner-token", 7, "admin_second", CancellationToken.None);

        Assert.True(result.Success);
        var linked = Assert.Single(settings.Current.SavedAccounts, account => account.IsLinkedAccount);
        Assert.Equal("account:9", linked.Id);
        Assert.Equal(7, linked.LinkedOwnerAccountId);
    }

    [Fact]
    public async Task SyncLinkedAccountSavesExistingLinkedProfileWithoutSwitchingSelectedAccount()
    {
        var gateway = new FakeAuthGateway(
            LinkedAccountResult.Successful("linked-token", "admin_2", "generated", "admin_2", 8));
        var credentials = new FakeCredentialStore();
        var settings = new FakeSettingsRepository();
        settings.Current.SelectedAccountId = "account:7";
        settings.Current.SavedAccounts.Add(LauncherAccountProfile.FromCredentials(
            "account:7",
            "admin",
            "admin",
            7));

        var useCase = new CreateLinkedAccountUseCase(gateway, credentials, settings);

        var result = await useCase.SyncExistingAsync("owner-token", 7, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("linked-token", result.Value.Token);
        Assert.Equal("account:8", result.Value.AccountSlotId);
        Assert.Equal("owner-token", gateway.SyncToken);
        Assert.Null(gateway.Username);
        Assert.NotNull(credentials.Saved);
        Assert.Equal("account:8", credentials.Saved.Value.Credentials.AccountId);
        Assert.Equal("admin_2", credentials.Saved.Value.Credentials.Username);
        Assert.Equal("generated", credentials.Saved.Value.Credentials.Password);
        Assert.False(credentials.Saved.Value.EnableAutoLogin);
        Assert.Equal("account:7", settings.Current.SelectedAccountId);
        var linked = Assert.Single(settings.Current.SavedAccounts, account => account.IsLinkedAccount);
        Assert.Equal(7, linked.LinkedOwnerAccountId);
        Assert.Equal(8, linked.AccountId);
    }

    [Fact]
    public async Task CreateLinkedAccountRejectsBlankRequestedUsername()
    {
        var gateway = new FakeAuthGateway(
            LinkedAccountResult.Successful("linked-token", "admin_2", "generated", "admin_2", 8));
        var useCase = new CreateLinkedAccountUseCase(gateway, new FakeCredentialStore(), new FakeSettingsRepository());

        var result = await useCase.ExecuteAsync("owner-token", 7, " ", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Auth.LinkedAccountUsernameRequired", result.Error?.Code);
        Assert.Null(gateway.Username);
    }

    private sealed class FakeAuthGateway : IAuthGateway
    {
        private readonly LinkedAccountResult _result;

        public FakeAuthGateway(LinkedAccountResult result)
        {
            _result = result;
        }

        public string? Token { get; private set; }
        public string? SyncToken { get; private set; }
        public string? Username { get; private set; }

        public Task<AuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<LinkedAccountResult> CreateLinkedAccountAsync(string token, string username, CancellationToken cancellationToken)
        {
            Token = token;
            Username = username;
            return Task.FromResult(_result);
        }

        public Task<LinkedAccountResult> GetLinkedAccountAsync(string token, CancellationToken cancellationToken)
        {
            SyncToken = token;
            return Task.FromResult(_result);
        }
    }

    private sealed class FakeCredentialStore : ICredentialStore
    {
        public (SavedCredentials Credentials, bool EnableAutoLogin)? Saved { get; private set; }
        public bool HasSavedCredentials => Saved is not null;

        public Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<SavedCredentials?>(null);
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
