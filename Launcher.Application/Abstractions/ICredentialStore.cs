using Launcher.Application.Auth;

namespace Launcher.Application.Abstractions;

/// <summary>
/// Persists credential material and credential metadata only.
/// </summary>
/// <remarks>
/// Implementations must not mutate launcher settings; <see cref="ISettingsRepository" />
/// remains the source of truth for AutoLoginEnabled.
/// </remarks>
public interface ICredentialStore
{
    bool HasSavedCredentials { get; }

    Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken);

    async Task<IReadOnlyList<SavedCredentials>> LoadAllAsync(CancellationToken cancellationToken)
    {
        var credentials = await LoadAsync(cancellationToken);
        return credentials is null ? Array.Empty<SavedCredentials>() : [credentials];
    }

    async Task<SavedCredentials?> LoadAsync(string? accountId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(accountId))
            return await LoadAsync(cancellationToken);

        var credentials = await LoadAllAsync(cancellationToken);
        return credentials.FirstOrDefault(account => account.AccountId == accountId);
    }

    Task SaveAsync(string username, string password, bool enableAutoLogin, CancellationToken cancellationToken);

    Task SaveAsync(SavedCredentials credentials, bool enableAutoLogin, CancellationToken cancellationToken)
    {
        return SaveAsync(credentials.Username, credentials.Password, enableAutoLogin, cancellationToken);
    }

    async Task RemoveAsync(string accountId, CancellationToken cancellationToken)
    {
        var stored = await LoadAsync(cancellationToken);
        if (stored?.AccountId == accountId)
            await ClearAsync(cancellationToken);
    }

    Task ClearAsync(CancellationToken cancellationToken);
}
