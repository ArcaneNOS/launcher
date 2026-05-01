using Launcher.Application.Abstractions;
using Launcher.Application.Common;

namespace Launcher.Application.Auth;

public sealed class SignInUseCase : ISignInUseCase
{
    private readonly IAuthGateway _authGateway;
    private readonly ICredentialStore _credentialStore;
    private readonly ISettingsRepository _settingsRepository;

    public SignInUseCase(
        IAuthGateway authGateway,
        ICredentialStore credentialStore,
        ISettingsRepository settingsRepository)
    {
        _authGateway = authGateway;
        _credentialStore = credentialStore;
        _settingsRepository = settingsRepository;
    }

    public async Task<ApplicationResult<AuthResult>> ExecuteAsync(
        SignInRequest request,
        CancellationToken cancellationToken = default)
    {
        var username = request.Username.Trim();
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return ApplicationResult<AuthResult>.Fail("Auth.InvalidCredentials", "Username and password are required.");
        }

        var authResult = await _authGateway.AuthenticateAsync(username, request.Password, cancellationToken);
        if (!authResult.Success)
        {
            return ApplicationResult<AuthResult>.Fail(
                authResult.ErrorCode ?? "Auth.Failed",
                authResult.ErrorMessage ?? "Authentication failed.");
        }

        if (request.RememberMe)
        {
            await _credentialStore.SaveAsync(username, request.Password, request.AutoLogin, cancellationToken);
        }
        else
        {
            await _credentialStore.ClearAsync(cancellationToken);
        }

        var settings = await _settingsRepository.LoadAsync(cancellationToken);
        settings.LastUsername = authResult.AccountName ?? username;
        settings.AutoLoginEnabled = request.RememberMe && request.AutoLogin;

        await _settingsRepository.SaveAsync(settings, cancellationToken);

        return ApplicationResult<AuthResult>.Ok(authResult);
    }
}
