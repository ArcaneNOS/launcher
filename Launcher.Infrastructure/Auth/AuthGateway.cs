using System.Net.Http.Json;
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
            var response = await _httpClient.PostAsJsonAsync(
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

            if (!response.IsSuccessStatusCode)
            {
                return AuthResult.Failed("Auth.ServerError", $"Server error: {response.StatusCode}");
            }

            var result = await response.Content.ReadFromJsonAsync<AuthApiResponse>(cancellationToken);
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
                result.AccountName ?? username,
                result.AccountId);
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

    private sealed class AuthApiResponse
    {
        public bool Success { get; set; }
        public string? Token { get; set; }
        public string? AccountName { get; set; }
        public long? AccountId { get; set; }
        public string? Error { get; set; }
    }
}
