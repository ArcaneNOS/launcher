using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Domain.Accounts;
using Launcher.Infrastructure.Settings;

namespace Launcher.Infrastructure.Auth;

public sealed class CredentialStore : ICredentialStore
{
    private readonly IAppDataPathProvider _paths;
    private readonly IProtectedDataProtector _protector;

    public CredentialStore(IAppDataPathProvider paths, IProtectedDataProtector protector)
    {
        _paths = paths;
        _protector = protector;
    }

    public bool HasSavedCredentials =>
        File.Exists(GetArcaneAccountsPath()) ||
        File.Exists(GetArcaneCredentialsPath()) ||
        File.Exists(GetLegacyCredentialsPath());

    public async Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken)
    {
        var accounts = await LoadAllAsync(cancellationToken);
        return accounts.Count == 0 ? null : accounts[0];
    }

    public async Task<IReadOnlyList<SavedCredentials>> LoadAllAsync(CancellationToken cancellationToken)
    {
        var accountsPath = GetArcaneAccountsPath();
        if (File.Exists(accountsPath))
        {
            try
            {
                var encryptedBytes = await File.ReadAllBytesAsync(accountsPath, cancellationToken);
                var plainBytes = _protector.Unprotect(encryptedBytes);
                var json = Encoding.UTF8.GetString(plainBytes);
                var accounts = JsonSerializer.Deserialize<List<StoredAccountCredentials>>(json) ?? [];
                return accounts
                    .Where(account => !string.IsNullOrWhiteSpace(account.AccountId))
                    .Select(ToSavedCredentials)
                    .ToArray();
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or CryptographicException)
            {
                await ClearAsync(cancellationToken);
                return Array.Empty<SavedCredentials>();
            }
        }

        var legacyCredentials = await LoadLegacySingleAsync(cancellationToken);
        if (legacyCredentials is null)
            return Array.Empty<SavedCredentials>();

        await SaveAsync(legacyCredentials, true, cancellationToken);
        return [legacyCredentials];
    }

    public async Task<SavedCredentials?> LoadAsync(string? accountId, CancellationToken cancellationToken)
    {
        var accounts = await LoadAllAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(accountId))
            return accounts.Count == 0 ? null : accounts[0];

        return accounts.FirstOrDefault(account => account.AccountId == accountId);
    }

    public async Task SaveAsync(
        string username,
        string password,
        bool enableAutoLogin,
        CancellationToken cancellationToken)
    {
        await SaveAsync(new SavedCredentials(username, password), enableAutoLogin, cancellationToken);
    }

    public async Task SaveAsync(
        SavedCredentials credentials,
        bool enableAutoLogin,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_paths.ArcaneLauncherFolder);

        var accounts = (await LoadAllWithoutMigratingAsync(cancellationToken)).ToList();
        var existingIndex = accounts.FindIndex(account => account.AccountId == credentials.AccountId);
        if (existingIndex >= 0)
            accounts[existingIndex] = credentials;
        else
            accounts.Add(credentials);

        await WriteAccountsAsync(accounts, cancellationToken);
        await WriteLegacyArcaneCredentialsAsync(credentials.Username, credentials.Password, cancellationToken);
    }

    public async Task RemoveAsync(string accountId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var accounts = (await LoadAllAsync(cancellationToken))
            .Where(account => account.AccountId != accountId)
            .ToArray();
        await WriteAccountsAsync(accounts, cancellationToken);
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var path in new[] { GetArcaneAccountsPath(), GetArcaneCredentialsPath(), GetLegacyCredentialsPath() })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        return Task.CompletedTask;
    }

    private async Task<SavedCredentials?> LoadLegacySingleAsync(CancellationToken cancellationToken)
    {
        var arcanePath = GetArcaneCredentialsPath();
        var legacyPath = GetLegacyCredentialsPath();
        var path = File.Exists(arcanePath) ? arcanePath : legacyPath;

        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var encryptedBytes = await File.ReadAllBytesAsync(path, cancellationToken);
            var plainBytes = _protector.Unprotect(encryptedBytes);
            var json = Encoding.UTF8.GetString(plainBytes);
            var credentials = JsonSerializer.Deserialize<StoredCredentials>(json);
            if (credentials == null)
            {
                return null;
            }

            if (path == legacyPath && !File.Exists(arcanePath))
            {
                await SaveAsync(credentials.Username, credentials.Password, true, cancellationToken);
            }

            var accountId = LauncherAccountProfile.CreateStableId(null, credentials.Username);
            return new SavedCredentials(
                accountId,
                credentials.Username,
                credentials.Password,
                credentials.Username,
                null);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or CryptographicException)
        {
            await ClearAsync(cancellationToken);
            return null;
        }
    }

    private async Task<IReadOnlyList<SavedCredentials>> LoadAllWithoutMigratingAsync(CancellationToken cancellationToken)
    {
        var accountsPath = GetArcaneAccountsPath();
        if (!File.Exists(accountsPath))
            return Array.Empty<SavedCredentials>();

        try
        {
            var encryptedBytes = await File.ReadAllBytesAsync(accountsPath, cancellationToken);
            var plainBytes = _protector.Unprotect(encryptedBytes);
            var json = Encoding.UTF8.GetString(plainBytes);
            var accounts = JsonSerializer.Deserialize<List<StoredAccountCredentials>>(json) ?? [];
            return accounts.Select(ToSavedCredentials).ToArray();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or CryptographicException)
        {
            await ClearAsync(cancellationToken);
            return Array.Empty<SavedCredentials>();
        }
    }

    private async Task WriteAccountsAsync(
        IReadOnlyCollection<SavedCredentials> accounts,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_paths.ArcaneLauncherFolder);
        var storedAccounts = accounts.Select(ToStoredCredentials).ToArray();
        var json = JsonSerializer.Serialize(storedAccounts);
        var plainBytes = Encoding.UTF8.GetBytes(json);
        var encryptedBytes = _protector.Protect(plainBytes);
        await File.WriteAllBytesAsync(GetArcaneAccountsPath(), encryptedBytes, cancellationToken);
    }

    private async Task WriteLegacyArcaneCredentialsAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(new StoredCredentials
        {
            Username = username,
            Password = password
        });
        var plainBytes = Encoding.UTF8.GetBytes(json);
        var encryptedBytes = _protector.Protect(plainBytes);
        await File.WriteAllBytesAsync(GetArcaneCredentialsPath(), encryptedBytes, cancellationToken);
    }

    private string GetArcaneAccountsPath()
    {
        return Path.Combine(_paths.ArcaneLauncherFolder, ".accounts");
    }

    private string GetArcaneCredentialsPath()
    {
        return Path.Combine(_paths.ArcaneLauncherFolder, ".credentials");
    }

    private string GetLegacyCredentialsPath()
    {
        return Path.Combine(_paths.LegacyLauncherFolder, ".credentials");
    }

    private static SavedCredentials ToSavedCredentials(StoredAccountCredentials credentials)
    {
        return new SavedCredentials(
            credentials.AccountId,
            credentials.Username,
            credentials.Password,
            string.IsNullOrWhiteSpace(credentials.DisplayName) ? credentials.Username : credentials.DisplayName,
            credentials.AccountNumericId);
    }

    private static StoredAccountCredentials ToStoredCredentials(SavedCredentials credentials)
    {
        return new StoredAccountCredentials
        {
            AccountId = credentials.AccountId,
            Username = credentials.Username,
            Password = credentials.Password,
            DisplayName = credentials.DisplayName,
            AccountNumericId = credentials.AccountNumericId
        };
    }

    private sealed class StoredCredentials
    {
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }

    private sealed class StoredAccountCredentials
    {
        public string AccountId { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public long? AccountNumericId { get; set; }
    }
}
