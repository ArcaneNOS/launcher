using Launcher.Application.Abstractions;
using Launcher.Application.Common;
using Launcher.Domain.Accounts;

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

        var accountSlotId = request.AccountSlotId ??
                            LauncherAccountProfile.CreateStableId(authResult.AccountId, username);
        var displayName = authResult.AccountName ?? username;
        var saveAccount = request.RememberMe || request.ForceRemember;

        if (saveAccount)
        {
            await _credentialStore.SaveAsync(
                new SavedCredentials(
                    accountSlotId,
                    username,
                    request.Password,
                    displayName,
                    authResult.AccountId),
                request.AutoLogin,
                cancellationToken);
        }
        else
        {
            await _credentialStore.ClearAsync(cancellationToken);
        }
        var settings = await _settingsRepository.LoadAsync(cancellationToken);
        settings.LastUsername = displayName;
        settings.AutoLoginEnabled = saveAccount && !request.ForceRemember && (request.AutoLogin || request.RememberMe);
        if (saveAccount)
        {
            settings.SelectedAccountId = accountSlotId;
            UpsertAccountProfile(settings.SavedAccounts, accountSlotId, username, displayName, authResult.AccountId);
        }
        else
        {
            settings.SelectedAccountId = null;
            settings.SavedAccounts.RemoveAll(account => account.Id == accountSlotId);
        }

        await _settingsRepository.SaveAsync(settings, cancellationToken);

        return ApplicationResult<AuthResult>.Ok(authResult.WithAccountSlotId(accountSlotId));
    }

    private static void UpsertAccountProfile(
        List<LauncherAccountProfile> accounts,
        string accountId,
        string username,
        string displayName,
        long? numericAccountId)
    {
        accounts.RemoveAll(account => account.Id == accountId);
        accounts.Add(LauncherAccountProfile.FromCredentials(
            accountId,
            username,
            displayName,
            numericAccountId));
    }
}
