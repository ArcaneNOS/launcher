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
    private readonly object _sync = new();
    private readonly Dictionary<string, string> _tokensByAccount = new(StringComparer.Ordinal);

    private CancellationTokenSource? _cts;
    private Task? _heartbeatTask;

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

    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return _heartbeatTask != null && !_heartbeatTask.IsCompleted;
            }
        }
    }

    public event EventHandler<string>? SessionInvalidated;

    public void Start(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return;

        var shouldStart = false;
        lock (_sync)
        {
            _tokensByAccount[GetTokenKey(token)] = token;

            if (_heartbeatTask == null || _heartbeatTask.IsCompleted || _cts == null)
            {
                _cts = new CancellationTokenSource();
                _heartbeatTask = Task.Run(() => HeartbeatLoopAsync(_cts.Token));
                shouldStart = true;
            }
        }

        if (shouldStart)
            _logger.LogInformation("[Heartbeat] Started");
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        Task? heartbeatTask;
        lock (_sync)
        {
            cts = _cts;
            heartbeatTask = _heartbeatTask;
            _cts = null;
            _heartbeatTask = null;
            _tokensByAccount.Clear();
        }

        if (cts != null)
        {
            cts.Cancel();

            // Never block the calling (UI) thread waiting for the loop to finish; the token
            // source is disposed once the loop has actually observed the cancellation.
            if (heartbeatTask != null)
            {
                heartbeatTask.ContinueWith(
                    _ => cts.Dispose(),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
            else
            {
                cts.Dispose();
            }
        }

        _logger.LogInformation("[Heartbeat] Stopped");
    }

    public async Task<bool> PulseAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return false;

        var hwid = _hwidService.GetHwid();
        var result = await SendHeartbeatAsync(token, hwid, cancellationToken);
        return result == HeartbeatResult.Success;
    }

    private async Task HeartbeatLoopAsync(CancellationToken ct)
    {
        var hwid = _hwidService.GetHwid();
        var retryCount = 0;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = await SendHeartbeatsAsync(hwid, ct);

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

                await Task.Delay(TimeSpan.FromSeconds(HeartbeatIntervalSeconds), ct);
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

    private async Task<HeartbeatResult> SendHeartbeatsAsync(string hwid, CancellationToken ct)
    {
        var tokens = SnapshotTokens();
        if (tokens.Count == 0)
            return HeartbeatResult.Success;

        var hasError = false;
        foreach (var token in tokens)
        {
            var result = await SendHeartbeatAsync(token, hwid, ct);
            if (result == HeartbeatResult.SessionInvalid)
            {
                RemoveToken(token);
                return HeartbeatResult.SessionInvalid;
            }

            if (result == HeartbeatResult.Error)
                hasError = true;
        }

        return hasError ? HeartbeatResult.Error : HeartbeatResult.Success;
    }

    private async Task<HeartbeatResult> SendHeartbeatAsync(string token, string hwid, CancellationToken ct)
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
                    Token = token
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
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return HeartbeatResult.Error;
        }
        catch (TaskCanceledException)
        {
            throw;
        }
    }

    private IReadOnlyList<string> SnapshotTokens()
    {
        lock (_sync)
        {
            return _tokensByAccount.Values.ToArray();
        }
    }

    private void RemoveToken(string token)
    {
        lock (_sync)
        {
            _tokensByAccount.Remove(GetTokenKey(token));
        }
    }

    private static string GetTokenKey(string token)
    {
        return JwtTokenParser.TryGetStringClaim(token, "account_id", out var accountId)
            ? accountId
            : token;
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
