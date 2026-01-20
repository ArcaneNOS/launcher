using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Launcher.Services.Interfaces;

namespace Launcher.Services;

/// <summary>
///     Authentication service with secure credential storage using Windows DPAPI
/// </summary>
public class AuthService : IAuthService
{
    private readonly string _credentialsPath;
    private readonly HttpClient _httpClient;
    private readonly ISettingsService _settingsService;
    private readonly IHwidService _hwidService;

    public AuthService(ISettingsService settingsService, IHwidService hwidService, IHttpClientFactory httpClientFactory)
    {
        _settingsService = settingsService;
        _hwidService = hwidService;

        var appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MythicTale", "Launcher");

        Directory.CreateDirectory(appDataPath);
        _credentialsPath = Path.Combine(appDataPath, ".credentials");

        _httpClient = httpClientFactory.CreateClient();
        _httpClient.Timeout = TimeSpan.FromSeconds(30);
    }

    public string? CurrentUsername { get; private set; }
    public string? CurrentToken { get; private set; }

    public bool HasSavedCredentials => File.Exists(_credentialsPath);

    public bool IsAutoLoginEnabled => _settingsService.Settings.AutoLoginEnabled;

    public async Task<AuthResult> AuthenticateAsync(string username, string password)
    {
        try
        {
            var authUrl = _settingsService.Settings.AuthServerUrl;
            var hwid = _hwidService.GetHwid();
            var isVm = _hwidService.IsVirtualMachine();
            var vmType = _hwidService.GetVmType();

            var response = await _httpClient.PostAsJsonAsync(
                $"{authUrl}/api/auth/login",
                new
                {
                    Username = username,
                    Password = password,
                    Hwid = hwid,
                    IsVirtualMachine = isVm,
                    VmType = vmType
                });

            if (!response.IsSuccessStatusCode)
                return new AuthResult
                {
                    Success = false,
                    Error = $"Server error: {response.StatusCode}"
                };

            var result = await response.Content.ReadFromJsonAsync<AuthApiResponse>();

            if (result == null)
                return new AuthResult
                {
                    Success = false,
                    Error = "Invalid server response"
                };

            if (result.Success && !string.IsNullOrEmpty(result.Token))
            {
                CurrentUsername = result.AccountName ?? username;
                CurrentToken = result.Token;
                _settingsService.Settings.LastUsername = CurrentUsername;
                await _settingsService.SaveAsync();
            }

            return new AuthResult
            {
                Success = result.Success,
                Token = result.Token,
                AccountName = result.AccountName,
                AccountId = result.AccountId,
                Error = result.Error
            };
        }
        catch (HttpRequestException ex)
        {
            return new AuthResult
            {
                Success = false,
                Error = $"Connection failed: {ex.Message}"
            };
        }
        catch (TaskCanceledException)
        {
            return new AuthResult
            {
                Success = false,
                Error = "Connection timeout"
            };
        }
    }

    public void SaveCredentials(string username, string password, bool enableAutoLogin)
    {
        var credentials = new StoredCredentials
        {
            Username = username,
            Password = password
        };

        var json = JsonSerializer.Serialize(credentials);
        var plainBytes = Encoding.UTF8.GetBytes(json);

        // Encrypt using Windows DPAPI (user-specific)
        var encryptedBytes = ProtectedData.Protect(
            plainBytes,
            null,
            DataProtectionScope.CurrentUser);

        File.WriteAllBytes(_credentialsPath, encryptedBytes);

        // Update settings
        _settingsService.Settings.AutoLoginEnabled = enableAutoLogin;
        _settingsService.Settings.LastUsername = username;
        _ = _settingsService.SaveAsync();

        CurrentUsername = username;
    }

    public (string username, string password)? LoadCredentials()
    {
        if (!File.Exists(_credentialsPath))
            return null;

        try
        {
            var encryptedBytes = File.ReadAllBytes(_credentialsPath);

            // Decrypt using Windows DPAPI
            var plainBytes = ProtectedData.Unprotect(
                encryptedBytes,
                null,
                DataProtectionScope.CurrentUser);

            var json = Encoding.UTF8.GetString(plainBytes);
            var credentials = JsonSerializer.Deserialize<StoredCredentials>(json);

            if (credentials == null)
                return null;

            CurrentUsername = credentials.Username;
            return (credentials.Username, credentials.Password);
        }
        catch (CryptographicException)
        {
            // Credentials corrupted or from different user - clear them
            ClearCredentials();
            return null;
        }
        catch (JsonException)
        {
            ClearCredentials();
            return null;
        }
    }

    public void ClearCredentials()
    {
        if (File.Exists(_credentialsPath))
            File.Delete(_credentialsPath);

        _settingsService.Settings.AutoLoginEnabled = false;
        _ = _settingsService.SaveAsync();

        CurrentUsername = null;
    }

    public void Logout()
    {
        CurrentUsername = null;
        CurrentToken = null;
    }

    public bool IsTokenExpired()
    {
        if (string.IsNullOrEmpty(CurrentToken))
            return true;

        try
        {
            // JWT format: header.payload.signature
            var parts = CurrentToken.Split('.');
            if (parts.Length != 3)
                return true;

            // Decode payload (base64url)
            var payload = parts[1];
            // Add padding if needed for base64
            payload = payload.Replace('-', '+').Replace('_', '/');
            switch (payload.Length % 4)
            {
                case 2: payload += "=="; break;
                case 3: payload += "="; break;
            }

            var jsonBytes = Convert.FromBase64String(payload);
            var json = Encoding.UTF8.GetString(jsonBytes);
            var claims = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);

            if (claims == null || !claims.TryGetValue("exp", out var expElement))
                return true;

            var exp = expElement.GetInt64();
            var expirationTime = DateTimeOffset.FromUnixTimeSeconds(exp);

            // Consider expired if less than 30 seconds remaining (buffer for network latency)
            return DateTimeOffset.UtcNow.AddSeconds(30) >= expirationTime;
        }
        catch
        {
            // If we can't parse the token, consider it expired
            return true;
        }
    }

    public async Task<bool> EnsureValidTokenAsync()
    {
        // If token is still valid, nothing to do
        if (!IsTokenExpired())
            return true;

        // Try to refresh using saved credentials
        var credentials = LoadCredentials();
        if (!credentials.HasValue)
            return false;

        var result = await AuthenticateAsync(credentials.Value.username, credentials.Value.password);
        return result.Success;
    }

    private class StoredCredentials
    {
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }

    private class AuthApiResponse
    {
        public bool Success { get; set; }
        public string? Token { get; set; }
        public string? AccountName { get; set; }
        public long? AccountId { get; set; }
        public string? Error { get; set; }
    }
}