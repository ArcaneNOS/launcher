using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Infrastructure.SystemInfo;

namespace Launcher.Infrastructure.Auth;

public sealed class AuthGateway : IAuthGateway
{
    private readonly HttpClient _httpClient;
    private readonly ISettingsRepository _settingsRepository;
    private readonly HwidService _hwidService;

    public AuthGateway(
        ISettingsRepository settingsRepository,
        HwidService hwidService,
        IHttpClientFactory httpClientFactory)
    {
        _settingsRepository = settingsRepository;
        _hwidService = hwidService;
        _httpClient = httpClientFactory.CreateClient();
        _httpClient.Timeout = TimeSpan.FromSeconds(30);
    }

    public async Task<AuthResult> AuthenticateAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        try
        {
            var settings = await _settingsRepository.LoadAsync(cancellationToken);
            var authUrl = settings.AuthServerUrl.TrimEnd('/');
            using var response = await _httpClient.PostAsJsonAsync(
                $"{authUrl}/api/auth/login",
                new
                {
                    Username = username,
                    Password = password,
                    Hwid = _hwidService.GetHwid(),
                    IsVirtualMachine = _hwidService.IsVirtualMachine(),
                    VmType = _hwidService.GetVmType()
                },
                cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var result = DeserializeAuthResponse(body);

            if (!response.IsSuccessStatusCode)
            {
                return AuthResult.Failed(
                    MapAuthenticationErrorCode(response.StatusCode, result?.Error),
                    result?.Error ?? $"Server error: {response.StatusCode}");
            }

            if (result == null)
            {
                return AuthResult.Failed("Auth.InvalidResponse", "Invalid server response.");
            }

            if (!result.Success || string.IsNullOrEmpty(result.Token))
            {
                return AuthResult.Failed("Auth.Failed", result.Error ?? "Authentication failed.");
            }

            return AuthResult.Successful(
                result.Token,
                result.User?.AccountName ?? result.AccountName ?? username,
                result.User?.AccountId ?? result.AccountId);
        }
        catch (HttpRequestException ex)
        {
            return AuthResult.Failed("Auth.ConnectionFailed", $"Connection failed: {ex.Message}");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return AuthResult.Failed("Auth.Timeout", "Connection timeout.");
        }
    }

    public async Task<LinkedAccountResult> CreateLinkedAccountAsync(
        string token,
        string username,
        CancellationToken cancellationToken)
    {
        try
        {
            var settings = await _settingsRepository.LoadAsync(cancellationToken);
            var webApiUrl = string.IsNullOrWhiteSpace(settings.NewsApiUrl)
                ? settings.AuthServerUrl.TrimEnd('/')
                : settings.NewsApiUrl.TrimEnd('/');
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{webApiUrl}/api/auth/linked-account");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Content = JsonContent.Create(new
            {
                Username = username
            });

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var result = string.IsNullOrWhiteSpace(body)
                ? null
                : JsonSerializer.Deserialize<LinkedAccountApiResponse>(
                    body,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (result == null)
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    return LinkedAccountResult.Failed(
                        "Auth.SessionExpired",
                        "Your session has expired. Please sign in again.");
                }

                return LinkedAccountResult.Failed("Auth.InvalidResponse", $"Invalid server response: {response.StatusCode}");
            }

            if (!response.IsSuccessStatusCode || !result.Success)
            {
                return LinkedAccountResult.Failed(
                    MapLinkedAccountErrorCode(response.StatusCode, "Auth.LinkedAccountFailed"),
                    result.Error ?? GetLinkedAccountFallbackError(response.StatusCode));
            }

            if (string.IsNullOrWhiteSpace(result.Token) ||
                string.IsNullOrWhiteSpace(result.Username) ||
                string.IsNullOrWhiteSpace(result.Password))
            {
                return LinkedAccountResult.Failed("Auth.InvalidResponse", "Linked account response is missing credentials.");
            }

            return LinkedAccountResult.Successful(
                result.Token,
                result.Username,
                result.Password,
                result.User?.AccountName ?? result.AccountName ?? result.Username,
                result.User?.AccountId ?? result.AccountId);
        }
        catch (HttpRequestException ex)
        {
            return LinkedAccountResult.Failed("Auth.ConnectionFailed", $"Connection failed: {ex.Message}");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return LinkedAccountResult.Failed("Auth.Timeout", "Connection timeout.");
        }
        catch (JsonException ex)
        {
            return LinkedAccountResult.Failed("Auth.InvalidResponse", $"Invalid server response: {ex.Message}");
        }
    }

    public async Task<LinkedAccountResult> GetLinkedAccountAsync(
        string token,
        CancellationToken cancellationToken)
    {
        try
        {
            var settings = await _settingsRepository.LoadAsync(cancellationToken);
            var webApiUrl = string.IsNullOrWhiteSpace(settings.NewsApiUrl)
                ? settings.AuthServerUrl.TrimEnd('/')
                : settings.NewsApiUrl.TrimEnd('/');
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{webApiUrl}/api/auth/linked-account/session");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var result = string.IsNullOrWhiteSpace(body)
                ? null
                : JsonSerializer.Deserialize<LinkedAccountApiResponse>(
                    body,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (result == null)
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    return LinkedAccountResult.Failed(
                        "Auth.SessionExpired",
                        "Your session has expired. Please sign in again.");
                }

                return LinkedAccountResult.Failed("Auth.InvalidResponse", $"Invalid server response: {response.StatusCode}");
            }

            if (!response.IsSuccessStatusCode || !result.Success)
            {
                return LinkedAccountResult.Failed(
                    MapLinkedAccountErrorCode(response.StatusCode, "Auth.LinkedAccountFailed"),
                    result.Error ?? GetLinkedAccountFallbackError(response.StatusCode));
            }

            if (string.IsNullOrWhiteSpace(result.Token) ||
                string.IsNullOrWhiteSpace(result.Username) ||
                string.IsNullOrWhiteSpace(result.Password))
            {
                return LinkedAccountResult.Failed("Auth.InvalidResponse", "Linked account response is missing credentials.");
            }

            return LinkedAccountResult.Successful(
                result.Token,
                result.Username,
                result.Password,
                result.User?.AccountName ?? result.AccountName ?? result.Username,
                result.User?.AccountId ?? result.AccountId);
        }
        catch (HttpRequestException ex)
        {
            return LinkedAccountResult.Failed("Auth.ConnectionFailed", $"Connection failed: {ex.Message}");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return LinkedAccountResult.Failed("Auth.Timeout", "Connection timeout.");
        }
        catch (JsonException ex)
        {
            return LinkedAccountResult.Failed("Auth.InvalidResponse", $"Invalid server response: {ex.Message}");
        }
    }

    private static AuthApiResponse? DeserializeAuthResponse(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<AuthApiResponse>(
                body,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string MapAuthenticationErrorCode(HttpStatusCode statusCode, string? error)
    {
        if (statusCode != HttpStatusCode.Unauthorized)
        {
            return "Auth.ServerError";
        }

        return NormalizeAuthError(error) switch
        {
            "invalid username or password" => "Auth.InvalidCredentials",
            "account is banned" => "Auth.AccountBanned",
            "account is not active" => "Auth.AccountInactive",
            "unable to create session. please try again." => "Auth.SessionCreateFailed",
            _ => "Auth.Unauthorized"
        };
    }

    private static string NormalizeAuthError(string? error)
    {
        return string.IsNullOrWhiteSpace(error)
            ? string.Empty
            : error.Trim().ToLowerInvariant();
    }

    private static string MapLinkedAccountErrorCode(HttpStatusCode statusCode, string fallbackCode)
    {
        return statusCode switch
        {
            HttpStatusCode.Unauthorized => "Auth.SessionExpired",
            HttpStatusCode.NotFound => "Auth.LinkedAccountNotFound",
            _ => fallbackCode
        };
    }

    private static string GetLinkedAccountFallbackError(HttpStatusCode statusCode)
    {
        return statusCode == HttpStatusCode.Unauthorized
            ? "Your session has expired. Please sign in again."
            : $"Server error: {statusCode}";
    }

    private class AuthApiResponse
    {
        public bool Success { get; set; }
        public string? Token { get; set; }
        public string? AccountName { get; set; }
        public long? AccountId { get; set; }
        public AuthUserApiResponse? User { get; set; }
        public string? Error { get; set; }
    }

    private sealed class LinkedAccountApiResponse : AuthApiResponse
    {
        public string? Username { get; set; }
        public string? Password { get; set; }
    }

    private sealed class AuthUserApiResponse
    {
        public long? AccountId { get; set; }
        public string? AccountName { get; set; }
    }
}
