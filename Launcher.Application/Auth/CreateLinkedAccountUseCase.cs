using Launcher.Application.Abstractions;
using Launcher.Application.Common;
using Launcher.Domain.Accounts;

namespace Launcher.Application.Auth;

public sealed class CreateLinkedAccountUseCase : ICreateLinkedAccountUseCase
{
    private readonly IAuthGateway _authGateway;
    private readonly ICredentialStore _credentialStore;
    private readonly ISettingsRepository _settingsRepository;

    public CreateLinkedAccountUseCase(
        IAuthGateway authGateway,
        ICredentialStore credentialStore,
        ISettingsRepository settingsRepository)
    {
        _authGateway = authGateway;
        _credentialStore = credentialStore;
        _settingsRepository = settingsRepository;
    }

    public async Task<ApplicationResult<AuthResult>> ExecuteAsync(
        string ownerToken,
        long ownerAccountId,
        string username,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ownerToken) || ownerAccountId <= 0)
        {
            return ApplicationResult<AuthResult>.Fail(
                "Auth.NotAuthenticated",
                "You must be signed in before creating a linked account.");
        }

        var requestedUsername = username.Trim();
        if (string.IsNullOrWhiteSpace(requestedUsername))
        {
            return ApplicationResult<AuthResult>.Fail(
                "Auth.LinkedAccountUsernameRequired",
                "Choose a username for the second account.");
        }

        var linked = await _authGateway.CreateLinkedAccountAsync(ownerToken, requestedUsername, cancellationToken);
        return await SaveLinkedAccountAsync(linked, ownerAccountId, cancellationToken);
    }

    public async Task<ApplicationResult<AuthResult>> SyncExistingAsync(
        string ownerToken,
        long ownerAccountId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ownerToken) || ownerAccountId <= 0)
        {
            return ApplicationResult<AuthResult>.Fail(
                "Auth.NotAuthenticated",
                "You must be signed in before syncing a linked account.");
        }

        var linked = await _authGateway.GetLinkedAccountAsync(ownerToken, cancellationToken);
        return await SaveLinkedAccountAsync(linked, ownerAccountId, cancellationToken);
    }

    private async Task<ApplicationResult<AuthResult>> SaveLinkedAccountAsync(
        LinkedAccountResult linked,
        long ownerAccountId,
        CancellationToken cancellationToken)
    {
        if (!linked.Success ||
            string.IsNullOrWhiteSpace(linked.Token) ||
            string.IsNullOrWhiteSpace(linked.Username) ||
            string.IsNullOrWhiteSpace(linked.Password))
        {
            return ApplicationResult<AuthResult>.Fail(
                linked.ErrorCode ?? "Auth.LinkedAccountFailed",
                linked.ErrorMessage ?? "Unable to create linked account.");
        }

        var displayName = string.IsNullOrWhiteSpace(linked.AccountName) ? linked.Username : linked.AccountName;
        var accountSlotId = LauncherAccountProfile.CreateStableId(linked.AccountId, linked.Username);
        await _credentialStore.SaveAsync(
            new SavedCredentials(
                accountSlotId,
                linked.Username,
                linked.Password,
                displayName,
                linked.AccountId),
            false,
            cancellationToken);

        var settings = await _settingsRepository.LoadAsync(cancellationToken);
        settings.SavedAccounts.RemoveAll(account =>
            account.Id == accountSlotId ||
            account.AccountId == linked.AccountId ||
            (account.IsLinkedAccount && account.LinkedOwnerAccountId == ownerAccountId));
        settings.SavedAccounts.Add(LauncherAccountProfile.FromCredentials(
            accountSlotId,
            linked.Username,
            displayName,
            linked.AccountId,
            isLinkedAccount: true,
            linkedOwnerAccountId: ownerAccountId));
        await _settingsRepository.SaveAsync(settings, cancellationToken);

        return ApplicationResult<AuthResult>.Ok(
            AuthResult.Successful(linked.Token, displayName, linked.AccountId).WithAccountSlotId(accountSlotId));
    }
}
