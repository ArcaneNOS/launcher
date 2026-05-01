using Launcher.Application.Abstractions;
using Launcher.Application.Common;

namespace Launcher.Application.Auth;

public sealed class AutoSignInUseCase : IAutoSignInUseCase
{
    private readonly IAuthGateway _authGateway;
    private readonly ICredentialStore _credentialStore;
    private readonly ISettingsRepository _settingsRepository;

    public AutoSignInUseCase(
        ICredentialStore credentialStore,
        IAuthGateway authGateway,
        ISettingsRepository settingsRepository)
    {
        _credentialStore = credentialStore;
        _authGateway = authGateway;
        _settingsRepository = settingsRepository;
    }

    public async Task<ApplicationResult<AuthResult>> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var settings = await _settingsRepository.LoadAsync(cancellationToken);
        if (!settings.AutoLoginEnabled)
        {
            return ApplicationResult<AuthResult>.Fail("Auth.AutoLoginDisabled", "Automatic login is disabled.");
        }

        var credentials = await _credentialStore.LoadAsync(cancellationToken);
        if (credentials is null)
        {
            return ApplicationResult<AuthResult>.Fail("Auth.NoSavedCredentials", "No saved credentials are available.");
        }

        var authResult = await _authGateway.AuthenticateAsync(
            credentials.Username,
            credentials.Password,
            cancellationToken);

        if (!authResult.Success)
        {
            return ApplicationResult<AuthResult>.Fail(
                authResult.ErrorCode ?? "Auth.Failed",
                authResult.ErrorMessage ?? "Authentication failed.");
        }

        settings.LastUsername = authResult.AccountName ?? credentials.Username;
        await _settingsRepository.SaveAsync(settings, cancellationToken);

        return ApplicationResult<AuthResult>.Ok(authResult);
    }
}
