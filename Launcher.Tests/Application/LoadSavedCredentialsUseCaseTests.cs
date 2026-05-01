using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Domain.Settings;

namespace Launcher.Tests.Application;

public sealed class LoadSavedCredentialsUseCaseTests
{
    [Fact]
    public async Task LoadSavedCredentialsReturnsCredentialsWhenAutoLoginDisabled()
    {
        var credentials = new FakeCredentialStore(new SavedCredentials("erwann", "secret"));
        var settings = new FakeSettingsRepository(new LauncherSettings { AutoLoginEnabled = false });
        var useCase = new LoadSavedCredentialsUseCase(credentials, settings);

        var result = await useCase.ExecuteAsync();

        Assert.True(result.Success);
        Assert.Equal("erwann", result.Value.Credentials.Username);
        Assert.Equal("secret", result.Value.Credentials.Password);
        Assert.False(result.Value.AutoLoginEnabled);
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

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        private readonly LauncherSettings _settings;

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
            throw new NotSupportedException();
        }
    }
}
