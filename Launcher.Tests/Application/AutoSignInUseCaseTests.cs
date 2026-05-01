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

    private sealed class FakeAuthGateway : IAuthGateway
    {
        public Task<AuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken)
        {
            return Task.FromResult(AuthResult.Successful("token", "Erwann", 42));
        }
    }

    private sealed class FakeCredentialStore : ICredentialStore
    {
        public bool HasSavedCredentials => false;

        public Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<SavedCredentials?>(null);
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
