namespace Launcher.Services.Interfaces;

/// <summary>
///     Result of authentication with the server
/// </summary>
public class AuthResult
{
    public bool Success { get; init; }
    public string? Token { get; init; }
    public string? AccountName { get; init; }
    public long? AccountId { get; init; }
    public string? Error { get; init; }
}

public interface IAuthService
{
    /// <summary>
    ///     Current username if logged in
    /// </summary>
    string? CurrentUsername { get; }

    /// <summary>
    ///     Current JWT token for game launch
    /// </summary>
    string? CurrentToken { get; }

    /// <summary>
    ///     Whether user has saved credentials for auto-login
    /// </summary>
    bool HasSavedCredentials { get; }

    /// <summary>
    ///     Whether auto-login is enabled
    /// </summary>
    bool IsAutoLoginEnabled { get; }

    /// <summary>
    ///     Authenticate with the server and get JWT token
    /// </summary>
    Task<AuthResult> AuthenticateAsync(string username, string password);

    /// <summary>
    ///     Save credentials securely for auto-login
    /// </summary>
    void SaveCredentials(string username, string password, bool enableAutoLogin);

    /// <summary>
    ///     Load saved credentials
    /// </summary>
    (string username, string password)? LoadCredentials();

    /// <summary>
    ///     Clear saved credentials and disable auto-login
    /// </summary>
    void ClearCredentials();

    /// <summary>
    ///     Clear current session (logout)
    /// </summary>
    void Logout();

    /// <summary>
    ///     Check if the current token is expired or about to expire
    /// </summary>
    bool IsTokenExpired();

    /// <summary>
    ///     Ensure we have a valid token, refreshing if needed using saved credentials
    /// </summary>
    /// <returns>True if token is valid, false if refresh failed</returns>
    Task<bool> EnsureValidTokenAsync();
}