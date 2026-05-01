using System.Net.Http;
using System.Net.Http.Json;
using Launcher.Application.Abstractions;
using Launcher.Infrastructure.SystemInfo;
using Microsoft.Extensions.Logging;

namespace Launcher.Infrastructure.Auth;

public class HeartbeatClient : IHeartbeatClient, IDisposable
{
    private readonly HwidService _hwidService;
    private readonly ISettingsRepository _settingsRepository;
    private readonly ILogger<HeartbeatClient> _logger;
    private readonly HttpClient _httpClient;

    private CancellationTokenSource? _cts;
    private Task? _heartbeatTask;
    private string? _currentToken;

    private const int HeartbeatIntervalSeconds = 30;
    private const int MaxRetries = 3;

    public HeartbeatClient(
        HwidService hwidService,
        ISettingsRepository settingsRepository,
        ILogger<HeartbeatClient> logger,
        IHttpClientFactory httpClientFactory)
    {
        _hwidService = hwidService;
        _settingsRepository = settingsRepository;
        _logger = logger;

        _httpClient = httpClientFactory.CreateClient();
        _httpClient.Timeout = TimeSpan.FromSeconds(10);
    }

    public bool IsRunning => _heartbeatTask != null && !_heartbeatTask.IsCompleted;

    public event EventHandler<string>? SessionInvalidated;

    public void Start(string token)
    {
        if (IsRunning)
            Stop();

        _currentToken = token;
        _cts = new CancellationTokenSource();

        _heartbeatTask = Task.Run(() => HeartbeatLoopAsync(_cts.Token));
        _logger.LogInformation("[Heartbeat] Started");
    }

    public void Stop()
    {
        if (_cts != null)
        {
            _cts.Cancel();

            // Wait for the heartbeat task to complete gracefully
            if (_heartbeatTask != null)
            {
                try
                {
                    _heartbeatTask.Wait(TimeSpan.FromSeconds(2));
                }
                catch (AggregateException)
                {
                    // Task was cancelled - expected behavior
                }
            }

            _cts.Dispose();
            _cts = null;
        }

        _heartbeatTask = null;
        _currentToken = null;
        _logger.LogInformation("[Heartbeat] Stopped");
    }

    private async Task HeartbeatLoopAsync(CancellationToken ct)
    {
        var hwid = _hwidService.GetHwid();
        var retryCount = 0;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(HeartbeatIntervalSeconds), ct);

                var result = await SendHeartbeatAsync(hwid, ct);

                if (result == HeartbeatResult.Success)
                {
                    retryCount = 0;
                }
                else if (result == HeartbeatResult.SessionInvalid)
                {
                    _logger.LogWarning("[Heartbeat] Session invalidated by server");
                    SessionInvalidated?.Invoke(this, "Session invalidated - you may have logged in from another device");
                    Stop();
                    return;
                }
                else if (result == HeartbeatResult.Error)
                {
                    retryCount++;
                    _logger.LogWarning("[Heartbeat] Failed, retry {Count}/{Max}", retryCount, MaxRetries);

                    if (retryCount >= MaxRetries)
                    {
                        _logger.LogError("[Heartbeat] Max retries reached, stopping");
                        SessionInvalidated?.Invoke(this, "Lost connection to server");
                        Stop();
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Heartbeat] Unexpected error");
                retryCount++;

                if (retryCount >= MaxRetries)
                {
                    SessionInvalidated?.Invoke(this, "Connection error");
                    Stop();
                    return;
                }
            }
        }
    }

    private async Task<HeartbeatResult> SendHeartbeatAsync(string hwid, CancellationToken ct)
    {
        try
        {
            var settings = await _settingsRepository.LoadAsync(ct);
            var authUrl = settings.AuthServerUrl.TrimEnd('/');
            var response = await _httpClient.PostAsJsonAsync(
                $"{authUrl}/api/session/heartbeat",
                new
                {
                    Hwid = hwid,
                    Token = _currentToken
                },
                ct);

            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content.ReadFromJsonAsync<HeartbeatResponse>(ct);
                return result?.Valid == true ? HeartbeatResult.Success : HeartbeatResult.SessionInvalid;
            }

            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized ||
                response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                return HeartbeatResult.SessionInvalid;
            }

            return HeartbeatResult.Error;
        }
        catch (HttpRequestException)
        {
            return HeartbeatResult.Error;
        }
        catch (TaskCanceledException)
        {
            throw;
        }
    }

    public void Dispose()
    {
        Stop();
        _httpClient.Dispose();
    }

    private enum HeartbeatResult
    {
        Success,
        SessionInvalid,
        Error
    }

    private class HeartbeatResponse
    {
        public bool Valid { get; set; }
    }
}
