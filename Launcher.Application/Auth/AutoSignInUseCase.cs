using Launcher.Application.Abstractions;
using Launcher.Application.Common;
using Launcher.Domain.Accounts;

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

    public async Task<ApplicationResult<AuthResult>> ExecuteAsync(
        string? accountId = null,
        CancellationToken cancellationToken = default)
    {
        var settings = await _settingsRepository.LoadAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(accountId) && !settings.AutoLoginEnabled)
        {
            return ApplicationResult<AuthResult>.Fail("Auth.AutoLoginDisabled", "Automatic login is disabled.");
        }

        var selectedAccountId = accountId ?? settings.SelectedAccountId;
        var credentials = await _credentialStore.LoadAsync(selectedAccountId, cancellationToken);
        if (credentials is null && accountId is null && !string.IsNullOrWhiteSpace(selectedAccountId))
            credentials = await _credentialStore.LoadAsync(cancellationToken);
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

        var accountSlotId = credentials.AccountId;
        var displayName = authResult.AccountName ?? credentials.DisplayName;
        settings.LastUsername = displayName;
        settings.SelectedAccountId = accountSlotId;
        UpsertAccountProfile(settings.SavedAccounts, accountSlotId, credentials.Username, displayName, authResult.AccountId);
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
