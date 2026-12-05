using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Infrastructure.Settings;
using Launcher.Infrastructure.SystemInfo;

namespace Launcher.Infrastructure.Auth;

public sealed class AuthGateway : IAuthGateway
{
    private readonly IHttpClientFactory _clients;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly LauncherEndpoints _endpoints;
    private readonly HwidService _hwidService;

    public AuthGateway(
        LauncherEndpoints endpoints,
        HwidService hwidService,
        IHttpClientFactory httpClientFactory)
    {
        _endpoints = endpoints;
        _hwidService = hwidService;
        _clients = httpClientFactory;
    }

    public async Task<AuthResult> AuthenticateAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        try
        {
            using var client = CreateClient();
            using var response = await client.PostAsJsonAsync(
                new Uri(_endpoints.ApiBase, "api/auth/login"),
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
            var result = DeserializeResponse<AuthApiResponse>(body);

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

    public Task<LinkedAccountResult> CreateLinkedAccountAsync(
        string token, string username, CancellationToken cancellationToken) =>
        SendLinkedAccountRequestAsync("api/auth/linked-account", token, new { Username = username }, cancellationToken);

    public Task<LinkedAccountResult> GetLinkedAccountAsync(string token, CancellationToken cancellationToken) =>
        SendLinkedAccountRequestAsync("api/auth/linked-account/session", token, null, cancellationToken);

    private async Task<LinkedAccountResult> SendLinkedAccountRequestAsync(
        string route, string token, object? body, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_endpoints.ApiBase, route));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body is not null)
                request.Content = JsonContent.Create(body);

            using var client = CreateClient();
            using var response = await client.SendAsync(request, cancellationToken);
            var result = DeserializeResponse<LinkedAccountApiResponse>(
                await response.Content.ReadAsStringAsync(cancellationToken));
            if (!response.IsSuccessStatusCode || result is { Success: false })
            {
                return LinkedAccountResult.Failed(
                    MapLinkedAccountErrorCode(response.StatusCode, "Auth.LinkedAccountFailed"),
                    result?.Error ?? GetLinkedAccountFallbackError(response.StatusCode));
            }
            if (result is null)
                return LinkedAccountResult.Failed("Auth.InvalidResponse", "Invalid linked account response.");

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
    }

    private HttpClient CreateClient()
    {
        var client = _clients.CreateClient(nameof(LauncherEndpoints));
        client.Timeout = TimeSpan.FromSeconds(30);
        return client;
    }

    private static T? DeserializeResponse<T>(string body) where T : class
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(body, JsonOptions);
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
