using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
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
        Assert.Equal(("erwann", "secret", true), credentials.Saved);
        Assert.Equal("Erwann", settings.Current.LastUsername);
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
        public (string Username, string Password, bool EnableAutoLogin)? Saved { get; private set; }

        public bool HasSavedCredentials => Saved is not null;

        public Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<SavedCredentials?>(null);
        }

        public Task SaveAsync(string username, string password, bool enableAutoLogin, CancellationToken cancellationToken)
        {
            Saved = (username, password, enableAutoLogin);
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
