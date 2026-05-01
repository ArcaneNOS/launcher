using Launcher.Application.Abstractions;
using Launcher.Application.Common;

namespace Launcher.Application.Auth;

public sealed class LoadSavedCredentialsUseCase : ILoadSavedCredentialsUseCase
{
    private readonly ICredentialStore _credentialStore;
    private readonly ISettingsRepository _settingsRepository;

    public LoadSavedCredentialsUseCase(
        ICredentialStore credentialStore,
        ISettingsRepository settingsRepository)
    {
        _credentialStore = credentialStore;
        _settingsRepository = settingsRepository;
    }

    public async Task<ApplicationResult<SavedSignInPreferences>> ExecuteAsync(
        CancellationToken cancellationToken = default)
    {
        var credentials = await _credentialStore.LoadAsync(cancellationToken);
        if (credentials is null)
        {
            return ApplicationResult<SavedSignInPreferences>.Fail(
                "Auth.NoSavedCredentials",
                "No saved credentials are available.");
        }

        var settings = await _settingsRepository.LoadAsync(cancellationToken);

        return ApplicationResult<SavedSignInPreferences>.Ok(
            new SavedSignInPreferences(credentials, settings.AutoLoginEnabled));
    }
}
