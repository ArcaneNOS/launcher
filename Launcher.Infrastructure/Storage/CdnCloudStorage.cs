using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Domain.Downloads;
using Launcher.Domain.Manifests;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Launcher.Infrastructure.Storage;

/// <summary>
///     Cloud storage service implementation that downloads public launcher payloads through the Arcane CDN.
/// </summary>
public sealed class CdnCloudStorage : ICloudStorageService
{
    public static readonly Uri DefaultBaseUri = new("https://cdn.arcanegn.com/");

    private readonly HttpClient _httpClient;
    private readonly ILogger<CdnCloudStorage> _logger;

    public CdnCloudStorage(
        HttpClient httpClient,
        ILogger<CdnCloudStorage>? logger = null)
    {
        _httpClient = httpClient;
        _logger = logger ?? NullLogger<CdnCloudStorage>.Instance;
        _httpClient.BaseAddress ??= ResolveBaseUri();
    }

    public static Uri ResolveBaseUri()
    {
        var configured = Environment.GetEnvironmentVariable("ARCANE_CDN_BASE_URL")
            ?? Environment.GetEnvironmentVariable("ARCANE_B2_CDN_BASE_URL");
        return string.IsNullOrWhiteSpace(configured)
            ? DefaultBaseUri
            : new Uri(EnsureTrailingSlash(configured.Trim()), UriKind.Absolute);
    }

    public async Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            const string manifestPath = "manifest.json";
            using var request = CreateNoCacheRequest(HttpMethod.Get, manifestPath);
            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            ThrowIfCdnRequestFailed("CDN manifest request failed", response, ResolveUri(manifestPath));

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var manifest = await JsonSerializer.DeserializeAsync<GameManifest>(stream, cancellationToken: cancellationToken);
            return manifest ?? throw new InvalidDataException(
                $"CDN manifest response was empty at {GetRequestUri(response)}");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (JsonException ex)
        {
            var wrapped = new InvalidDataException(
                $"CDN manifest response is invalid JSON at {ResolveUri("manifest.json")}: {ex.Message}",
                ex);
            _logger.LogError(wrapped, "CDN manifest JSON parse failed");
            throw wrapped;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error fetching manifest: {ex.Message}");
            _logger.LogError(ex, "CDN manifest fetch failed");
            throw;
        }
    }

    public async Task DownloadFileAsync(
        string remotePath,
        string localPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedRemotePath = NormalizeRemotePath(remotePath);
        using var request = CreateNoCacheRequest(HttpMethod.Get, normalizedRemotePath);
        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        ThrowIfCdnRequestFailed("CDN file request failed", response, ResolveUri(normalizedRemotePath));

        var directory = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var output = new FileStream(localPath, FileMode.Create, FileAccess.Write, FileShare.None);

        await CopyWithProgressAsync(
            input,
            output,
            remotePath,
            response.Content.Headers.ContentLength ?? 0,
            progress,
            cancellationToken);
    }

    public async Task DownloadChunkAsync(
        string remotePath,
        string localPath,
        long offset,
        long length,
        CancellationToken cancellationToken = default)
    {
        var normalizedRemotePath = NormalizeRemotePath(remotePath);
        using var request = CreateNoCacheRequest(HttpMethod.Get, normalizedRemotePath);
        request.Headers.Range = new RangeHeaderValue(offset, offset + length - 1);

        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        ThrowIfCdnRequestFailed("CDN chunk request failed", response, ResolveUri(normalizedRemotePath));

        var directory = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        await using var fileStream = new FileStream(localPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        fileStream.Seek(offset, SeekOrigin.Begin);

        await using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        await responseStream.CopyToAsync(fileStream, cancellationToken);
    }

    public async Task<bool> FileExistsAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        using var request = CreateNoCacheRequest(HttpMethod.Head, NormalizeRemotePath(remotePath));
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        return response.IsSuccessStatusCode;
    }

    public async Task<string> GetFileHashAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        using var request = CreateNoCacheRequest(HttpMethod.Head, NormalizeRemotePath(remotePath));
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return response.Headers.ETag?.Tag.Trim('"') ?? string.Empty;
    }

    private static async Task CopyWithProgressAsync(
        Stream input,
        Stream output,
        string remotePath,
        long totalBytes,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        var stopwatch = Stopwatch.StartNew();
        long downloaded = 0;
        long lastReported = 0;

        while (true)
        {
            var read = await input.ReadAsync(buffer, cancellationToken);
            if (read == 0)
                break;

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            downloaded += read;

            var elapsed = stopwatch.Elapsed.TotalSeconds;
            var delta = downloaded - lastReported;
            var speed = elapsed > 0 ? delta / elapsed : 0;
            lastReported = downloaded;
            stopwatch.Restart();

            var remaining = speed > 0 && totalBytes > downloaded
                ? TimeSpan.FromSeconds((totalBytes - downloaded) / speed)
                : TimeSpan.Zero;

            progress?.Report(new DownloadProgress
            {
                FileName = Path.GetFileName(remotePath),
                BytesDownloaded = downloaded,
                TotalBytes = totalBytes,
                SpeedBytesPerSecond = speed,
                EstimatedTimeRemaining = remaining
            });
        }
    }

    private static string NormalizeRemotePath(string remotePath)
    {
        if (string.IsNullOrWhiteSpace(remotePath))
            throw new ArgumentException("Remote path is required.", nameof(remotePath));

        return remotePath.Replace('\\', '/').TrimStart('/');
    }

    private static string EnsureTrailingSlash(string url)
    {
        return url.EndsWith("/", StringComparison.Ordinal) ? url : $"{url}/";
    }

    private static HttpRequestMessage CreateNoCacheRequest(HttpMethod method, string remotePath)
    {
        var request = new HttpRequestMessage(method, remotePath);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        request.Headers.Pragma.Add(new NameValueHeaderValue("no-cache"));
        return request;
    }

    private static void ThrowIfCdnRequestFailed(
        string operation,
        HttpResponseMessage response,
        Uri fallbackUri)
    {
        if (response.IsSuccessStatusCode)
            return;

        var statusCode = (int)response.StatusCode;
        var reason = string.IsNullOrWhiteSpace(response.ReasonPhrase)
            ? response.StatusCode.ToString()
            : response.ReasonPhrase;
        throw new HttpRequestException(
            $"{operation}: HTTP {statusCode} {reason} at {GetRequestUri(response, fallbackUri)}",
            null,
            response.StatusCode);
    }

    private static string GetRequestUri(HttpResponseMessage response, Uri? fallbackUri = null)
    {
        return response.RequestMessage?.RequestUri?.ToString() ??
               fallbackUri?.ToString() ??
               "unknown CDN URL";
    }

    private Uri ResolveUri(string remotePath)
    {
        return new Uri(_httpClient.BaseAddress ?? ResolveBaseUri(), NormalizeRemotePath(remotePath));
    }
}
