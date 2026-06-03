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
    private const int MaxDownloadAttempts = 5;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(150);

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
            using var response = await _httpClient.GetAsync(
                manifestPath,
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
        var directory = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        for (var attempt = 1; attempt <= MaxDownloadAttempts; attempt++)
        {
            var existingLength = GetExistingFileLength(localPath);
            try
            {
                using var response = await SendFileRequestAsync(
                    normalizedRemotePath,
                    existingLength,
                    cancellationToken);

                if (existingLength > 0 &&
                    IsRejectedResumeResponse(response.StatusCode))
                {
                    response.Dispose();
                    existingLength = 0;
                    using var fullResponse = await SendFileRequestAsync(
                        normalizedRemotePath,
                        existingLength,
                        cancellationToken);

                    await WriteDownloadResponseAsync(
                        fullResponse,
                        remotePath,
                        localPath,
                        existingLength,
                        progress,
                        cancellationToken);
                    return;
                }

                await WriteDownloadResponseAsync(
                    response,
                    remotePath,
                    localPath,
                    existingLength,
                    progress,
                    cancellationToken);
                return;
            }
            catch (Exception ex) when (ShouldRetryDownload(ex, attempt, cancellationToken))
            {
                _logger.LogWarning(
                    ex,
                    "CDN file download interrupted for {Path}; retrying from byte {Offset} ({Attempt}/{MaxAttempts})",
                    remotePath,
                    GetExistingFileLength(localPath),
                    attempt + 1,
                    MaxDownloadAttempts);
                await DelayBeforeRetryAsync(cancellationToken);
            }
        }
    }

    private async Task<HttpResponseMessage> SendFileRequestAsync(
        string normalizedRemotePath,
        long existingLength,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, normalizedRemotePath);
        if (existingLength > 0)
            request.Headers.Range = new RangeHeaderValue(existingLength, null);

        return await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
    }

    private async Task WriteDownloadResponseAsync(
        HttpResponseMessage response,
        string remotePath,
        string localPath,
        long existingLength,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var normalizedRemotePath = NormalizeRemotePath(remotePath);
        ThrowIfCdnRequestFailed("CDN file request failed", response, ResolveUri(normalizedRemotePath));

        var isResume = existingLength > 0 && response.StatusCode == HttpStatusCode.PartialContent;
        var initialBytes = isResume ? existingLength : 0;
        var contentLength = response.Content.Headers.ContentLength ?? 0;
        var totalBytes = isResume
            ? response.Content.Headers.ContentRange?.Length ?? existingLength + contentLength
            : contentLength;

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var output = new FileStream(
            localPath,
            isResume ? FileMode.OpenOrCreate : FileMode.Create,
            FileAccess.Write,
            FileShare.None);
        if (isResume)
            output.Seek(existingLength, SeekOrigin.Begin);

        await CopyWithProgressAsync(
            input,
            output,
            remotePath,
            totalBytes,
            initialBytes,
            progress,
            cancellationToken);
    }

    public async Task DownloadChunkAsync(
        string remotePath,
        string localPath,
        long offset,
        long length,
        CancellationToken cancellationToken = default,
        IProgress<long>? progress = null)
    {
        var normalizedRemotePath = NormalizeRemotePath(remotePath);

        for (var attempt = 1; attempt <= MaxDownloadAttempts; attempt++)
        {
            try
            {
                await DownloadChunkOnceAsync(
                    normalizedRemotePath,
                    remotePath,
                    localPath,
                    offset,
                    length,
                    progress,
                    cancellationToken);
                return;
            }
            catch (Exception ex) when (ShouldRetryDownload(ex, attempt, cancellationToken))
            {
                _logger.LogWarning(
                    ex,
                    "CDN chunk download interrupted for {Path} at {Offset}+{Length}; retrying ({Attempt}/{MaxAttempts})",
                    remotePath,
                    offset,
                    length,
                    attempt + 1,
                    MaxDownloadAttempts);
                await DelayBeforeRetryAsync(cancellationToken);
            }
        }
    }

    private async Task DownloadChunkOnceAsync(
        string normalizedRemotePath,
        string remotePath,
        string localPath,
        long offset,
        long length,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, normalizedRemotePath);
        request.Headers.Range = new RangeHeaderValue(offset, offset + length - 1);

        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        ThrowIfCdnRequestFailed("CDN chunk request failed", response, ResolveUri(normalizedRemotePath));
        if (response.StatusCode != HttpStatusCode.PartialContent)
            throw new HttpRequestException(
                $"CDN chunk request failed: expected HTTP 206 Partial Content at {GetRequestUri(response, ResolveUri(normalizedRemotePath))}",
                null,
                response.StatusCode);

        var directory = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        await using var fileStream = new FileStream(localPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
        fileStream.Seek(offset, SeekOrigin.Begin);

        await using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        await CopyChunkWithProgressAsync(responseStream, fileStream, length, progress, cancellationToken);
    }

    private static async Task CopyChunkWithProgressAsync(
        Stream input,
        Stream output,
        long length,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        long downloaded = 0;

        while (downloaded < length)
        {
            var read = await input.ReadAsync(buffer, cancellationToken);
            if (read == 0)
                break;

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            downloaded += read;
            progress?.Report(Math.Min(downloaded, length));
        }
    }

    public async Task<bool> FileExistsAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, NormalizeRemotePath(remotePath));
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        return response.IsSuccessStatusCode;
    }

    public async Task<string> GetFileHashAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, NormalizeRemotePath(remotePath));
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return response.Headers.ETag?.Tag.Trim('"') ?? string.Empty;
    }

    private static async Task DelayBeforeRetryAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(RetryDelay, cancellationToken);
    }

    private static bool ShouldRetryDownload(
        Exception exception,
        int attempt,
        CancellationToken cancellationToken)
    {
        return attempt < MaxDownloadAttempts &&
               !cancellationToken.IsCancellationRequested &&
               IsPrematureResponseException(exception);
    }

    private static bool IsPrematureResponseException(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is OperationCanceledException)
                return false;

            var typeName = current.GetType().FullName;
            if (typeName == "System.Net.Http.HttpIOException")
                return true;

            if (current is IOException or HttpRequestException)
            {
                var message = current.Message;
                if (message.Contains("ResponseEnded", StringComparison.OrdinalIgnoreCase) ||
                    message.Contains("response ended prematurely", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsRejectedResumeResponse(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.RequestedRangeNotSatisfiable or HttpStatusCode.BadRequest;
    }

    private static async Task CopyWithProgressAsync(
        Stream input,
        Stream output,
        string remotePath,
        long totalBytes,
        long initialBytes,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        var stopwatch = Stopwatch.StartNew();
        var downloaded = initialBytes;
        var lastReported = initialBytes;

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

    private static long GetExistingFileLength(string localPath)
    {
        try
        {
            return File.Exists(localPath) ? new FileInfo(localPath).Length : 0;
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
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
