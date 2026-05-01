using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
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
        File.Exists(GetArcaneCredentialsPath()) ||
        File.Exists(GetLegacyCredentialsPath());

    public async Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken)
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

            return new SavedCredentials(credentials.Username, credentials.Password);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or CryptographicException)
        {
            await ClearAsync(cancellationToken);
            return null;
        }
    }

    public async Task SaveAsync(
        string username,
        string password,
        bool enableAutoLogin,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_paths.ArcaneLauncherFolder);
        var json = JsonSerializer.Serialize(new StoredCredentials
        {
            Username = username,
            Password = password
        });
        var plainBytes = Encoding.UTF8.GetBytes(json);
        cancellationToken.ThrowIfCancellationRequested();
        var encryptedBytes = _protector.Protect(plainBytes);
        await File.WriteAllBytesAsync(GetArcaneCredentialsPath(), encryptedBytes, cancellationToken);
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var path in new[] { GetArcaneCredentialsPath(), GetLegacyCredentialsPath() })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        return Task.CompletedTask;
    }

    private string GetArcaneCredentialsPath()
    {
        return Path.Combine(_paths.ArcaneLauncherFolder, ".credentials");
    }

    private string GetLegacyCredentialsPath()
    {
        return Path.Combine(_paths.LegacyLauncherFolder, ".credentials");
    }

    private sealed class StoredCredentials
    {
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }
}
