using System.Security.Cryptography;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Domain.Accounts;
using Launcher.Infrastructure.Settings;

namespace Launcher.Infrastructure.Auth;

public sealed class CredentialStore(IAppDataPathProvider paths, IProtectedDataProtector protector) : ICredentialStore
{
    private readonly SemaphoreSlim _access = new(1, 1);
    private readonly string _accounts = Path.Combine(paths.ArcaneLauncherFolder, ".accounts");
    private readonly string[] _legacyFiles =
    [
        Path.Combine(paths.ArcaneLauncherFolder, ".credentials"),
        Path.Combine(paths.LegacyLauncherFolder, ".credentials")
    ];

    public bool HasSavedCredentials => File.Exists(_accounts) || _legacyFiles.Any(File.Exists);

    public async Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken) =>
        (await LoadAllAsync(cancellationToken)).FirstOrDefault();

    public async Task<SavedCredentials?> LoadAsync(string? accountId, CancellationToken cancellationToken)
    {
        var accounts = await LoadAllAsync(cancellationToken);
        return string.IsNullOrWhiteSpace(accountId)
            ? accounts.FirstOrDefault()
            : accounts.FirstOrDefault(account => account.AccountId == accountId);
    }

    public async Task<IReadOnlyList<SavedCredentials>> LoadAllAsync(CancellationToken cancellationToken)
    {
        await _access.WaitAsync(cancellationToken);
        try
        {
            return await ReadOrMigrateAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is JsonException or CryptographicException)
        {
            // A damaged vault cannot supply a login. Leave it intact for recovery.
            return [];
        }
        finally
        {
            _access.Release();
        }
    }

    public Task SaveAsync(string username, string password, bool enableAutoLogin, CancellationToken cancellationToken) =>
        SaveAsync(new SavedCredentials(username, password), enableAutoLogin, cancellationToken);

    public async Task SaveAsync(SavedCredentials credentials, bool enableAutoLogin, CancellationToken cancellationToken)
    {
        await _access.WaitAsync(cancellationToken);
        try
        {
            var accounts = await ReadOrMigrateAsync(cancellationToken);
            var legacyId = LauncherAccountProfile.CreateStableId(null, credentials.Username);
            if (credentials.AccountNumericId is not null && legacyId != credentials.AccountId)
                accounts.RemoveAll(a => a.AccountId == legacyId);
            var index = accounts.FindIndex(a => a.AccountId == credentials.AccountId);
            if (index < 0)
                accounts.Add(credentials);
            else
                accounts[index] = credentials;
            await WriteAccountsAsync(accounts, cancellationToken);
        }
        finally
        {
            _access.Release();
        }
    }

    public async Task RemoveAsync(string accountId, CancellationToken cancellationToken)
    {
        await _access.WaitAsync(cancellationToken);
        try
        {
            List<SavedCredentials> accounts;
            try
            {
                accounts = await ReadOrMigrateAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is JsonException or CryptographicException)
            {
                // No readable account can be selected. An unremembered login can still proceed.
                return;
            }
            if (accounts.RemoveAll(a => a.AccountId == accountId) > 0)
                await WriteAccountsAsync(accounts, cancellationToken);
        }
        finally
        {
            _access.Release();
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _access.WaitAsync(cancellationToken);
        try
        {
            // Delete fallback files first so a retry cannot re-import a forgotten account.
            DeleteLegacyFiles();
            if (File.Exists(_accounts))
                File.Delete(_accounts);
        }
        finally
        {
            _access.Release();
        }
    }

    private async Task<List<SavedCredentials>> ReadOrMigrateAsync(CancellationToken cancellationToken)
    {
        if (File.Exists(_accounts))
        {
            var stored = await ReadAsync<List<SavedCredentials?>>(_accounts, cancellationToken);
            var accounts = new List<SavedCredentials>();
            foreach (var account in stored)
            {
                if (account is null || string.IsNullOrWhiteSpace(account.AccountId))
                    continue;
                accounts.Add(string.IsNullOrWhiteSpace(account.DisplayName)
                    ? account with { DisplayName = account.Username }
                    : account);
            }
            // Also finishes cleanup if an older version or an interrupted migration left a mirror.
            DeleteLegacyFiles();
            return accounts;
        }

        var migrated = new List<SavedCredentials>();
        foreach (var path in _legacyFiles.Where(File.Exists))
        {
            var legacy = await ReadAsync<LegacyCredentials>(path, cancellationToken);
            if (!string.IsNullOrWhiteSpace(legacy.Username) &&
                migrated.All(a => !string.Equals(a.Username, legacy.Username, StringComparison.OrdinalIgnoreCase)))
                migrated.Add(new SavedCredentials(legacy.Username, legacy.Password));
        }
        if (migrated.Count > 0)
            await WriteAccountsAsync(migrated, cancellationToken);
        return migrated;
    }

    private async Task<T> ReadAsync<T>(string path, CancellationToken cancellationToken)
    {
        var encrypted = await File.ReadAllBytesAsync(path, cancellationToken);
        var plaintext = protector.Unprotect(encrypted);
        try
        {
            return JsonSerializer.Deserialize<T>(plaintext) ?? throw new JsonException("Empty credential record.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private async Task WriteAccountsAsync(List<SavedCredentials> accounts, CancellationToken cancellationToken)
    {
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(accounts);
        try
        {
            await AtomicFile.WriteAsync(_accounts, protector.Protect(plaintext), cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
        DeleteLegacyFiles();
        if (accounts.Count == 0)
            File.Delete(_accounts);
    }

    private void DeleteLegacyFiles()
    {
        foreach (var path in _legacyFiles.Where(File.Exists))
            File.Delete(path);
    }

    private sealed record LegacyCredentials(string Username, string Password);
}
