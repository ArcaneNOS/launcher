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

    Task SaveAsync(string username, string password, bool enableAutoLogin, CancellationToken cancellationToken);

    Task ClearAsync(CancellationToken cancellationToken);
}
