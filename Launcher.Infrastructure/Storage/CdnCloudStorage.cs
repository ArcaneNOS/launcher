using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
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

    /// <summary>
    ///     The manifest is the gate for every launch: a single slow CDN response used to fail
    ///     the whole update check, so it gets several attempts with a short per-attempt
    ///     headers budget instead of one attempt with the full budget.
    /// </summary>
    private const int MaxManifestAttempts = 4;
    private static readonly TimeSpan ManifestResponseHeadersTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     How many times a transfer crawling below the minimum rate is abandoned for a fresh
    ///     connection before the watchdog gives up and lets the transfer crawl to completion.
    ///     Giving up (instead of failing) protects genuinely slow connections.
    /// </summary>
    private const int MaxThroughputRetries = 4;
    private const long DefaultMinTransferRateBytesPerSecond = 16 * 1024;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan DefaultResponseHeadersTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DefaultReadStallTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DefaultMinTransferRateGracePeriod = TimeSpan.FromSeconds(20);

    private readonly HttpClient _httpClient;
    private readonly ILogger<CdnCloudStorage> _logger;
    private readonly TimeSpan _responseHeadersTimeout;
    private readonly TimeSpan _readStallTimeout;
    private readonly long _minTransferRateBytesPerSecond;
    private readonly TimeSpan _minTransferRateGracePeriod;

    public CdnCloudStorage(
        HttpClient httpClient,
        ILogger<CdnCloudStorage>? logger = null,
        TimeSpan? responseHeadersTimeout = null,
        TimeSpan? readStallTimeout = null,
        long? minTransferRateBytesPerSecond = null,
        TimeSpan? minTransferRateGracePeriod = null)
    {
        _httpClient = httpClient;
        _logger = logger ?? NullLogger<CdnCloudStorage>.Instance;
        _responseHeadersTimeout = responseHeadersTimeout ?? DefaultResponseHeadersTimeout;
        _readStallTimeout = readStallTimeout ?? DefaultReadStallTimeout;
        _minTransferRateBytesPerSecond = minTransferRateBytesPerSecond ?? DefaultMinTransferRateBytesPerSecond;
        _minTransferRateGracePeriod = minTransferRateGracePeriod ?? DefaultMinTransferRateGracePeriod;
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
        var attempt = 1;
        while (true)
        {
            try
            {
                return await FetchManifestOnceAsync(cancellationToken);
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
            catch (Exception ex) when (
                attempt < MaxManifestAttempts &&
                !cancellationToken.IsCancellationRequested &&
                IsPrematureResponseException(ex))
            {
                _logger.LogWarning(
                    ex,
                    "CDN manifest fetch failed; retrying ({Attempt}/{MaxAttempts})",
                    attempt + 1,
                    MaxManifestAttempts);
                attempt++;
                await DelayBeforeRetryAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "CDN manifest fetch failed");
                throw;
            }
        }
    }

    private async Task<GameManifest?> FetchManifestOnceAsync(CancellationToken cancellationToken)
    {
        const string manifestPath = "manifest.json";
        var headersTimeout = _responseHeadersTimeout < ManifestResponseHeadersTimeout
            ? _responseHeadersTimeout
            : ManifestResponseHeadersTimeout;
        using var request = CreateRequest(HttpMethod.Get, manifestPath);
        using var response = await SendWithHeadersTimeoutAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken,
            headersTimeout);
        ThrowIfCdnRequestFailed("CDN manifest request failed", response, ResolveUri(manifestPath));

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var manifest = await JsonSerializer.DeserializeAsync<GameManifest>(stream, cancellationToken: cancellationToken);
        return manifest ?? throw new InvalidDataException(
            $"CDN manifest response was empty at {GetRequestUri(response)}");
    }

    public async Task<string?> DownloadFileAsync(
        string remotePath,
        string localPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedRemotePath = NormalizeRemotePath(remotePath);
        var directory = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        // Hashing the bytes as they stream in costs nothing next to network I/O and lets the
        // caller verify the finished file without re-reading it from disk.
        using var contentHasher = new ContentHasher();

        var throughputTrips = 0;
        var attempt = 1;
        while (attempt <= MaxDownloadAttempts)
        {
            var existingLength = GetExistingFileLength(localPath);
            var minTransferRate = throughputTrips < MaxThroughputRetries ? _minTransferRateBytesPerSecond : 0;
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
                        contentHasher,
                        minTransferRate,
                        progress,
                        cancellationToken);
                    return contentHasher.FinalizeHex();
                }

                await WriteDownloadResponseAsync(
                    response,
                    remotePath,
                    localPath,
                    existingLength,
                    contentHasher,
                    minTransferRate,
                    progress,
                    cancellationToken);
                return contentHasher.FinalizeHex();
            }
            catch (TransferTooSlowException ex) when (
                throughputTrips < MaxThroughputRetries &&
                !cancellationToken.IsCancellationRequested)
            {
                // A degraded connection that trickles bytes never trips the stall timeout but
                // can drag a download out for ages; drop it and resume on a fresh connection.
                throughputTrips++;
                _logger.LogWarning(
                    ex,
                    "CDN transfer for {Path} fell below the minimum rate; reconnecting and resuming from byte {Offset} ({Trip}/{MaxTrips})",
                    remotePath,
                    GetExistingFileLength(localPath),
                    throughputTrips,
                    MaxThroughputRetries);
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
                attempt++;
                await DelayBeforeRetryAsync(cancellationToken);
            }
        }

        // Unreachable: the last attempt either returns or rethrows from the catch filter.
        return null;
    }

    private async Task<HttpResponseMessage> SendFileRequestAsync(
        string normalizedRemotePath,
        long existingLength,
        CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, normalizedRemotePath);
        if (existingLength > 0)
            request.Headers.Range = new RangeHeaderValue(existingLength, null);

        return await SendWithHeadersTimeoutAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
    }

    /// <summary>
    ///     Sends a request with a timeout covering connect + response headers only. The
    ///     registered HttpClient has no overall timeout (large payloads legitimately take
    ///     longer than any fixed budget); body reads are guarded per-read by the stall timeout.
    /// </summary>
    private async Task<HttpResponseMessage> SendWithHeadersTimeoutAsync(
        HttpRequestMessage request,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken,
        TimeSpan? headersTimeout = null)
    {
        var timeout = headersTimeout ?? _responseHeadersTimeout;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            return await _httpClient.SendAsync(request, completionOption, timeoutCts.Token);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"CDN did not return response headers within {timeout.TotalSeconds:0} seconds at {request.RequestUri}.",
                ex);
        }
    }

    /// <summary>
    ///     Detects transfers that are alive but crawling: a connection trickling a few bytes
    ///     per minute never trips the per-read stall timeout yet can stretch the tail of a
    ///     download out for half an hour. Below the minimum average rate (after a grace
    ///     period) the transfer is abandoned so the caller can retry on a fresh connection.
    /// </summary>
    private static void ThrowIfTransferTooSlow(
        Stopwatch transferStopwatch,
        long transferredBytes,
        long minTransferRateBytesPerSecond,
        TimeSpan gracePeriod)
    {
        if (minTransferRateBytesPerSecond <= 0)
            return;

        var elapsed = transferStopwatch.Elapsed;
        if (elapsed <= gracePeriod)
            return;

        var bytesPerSecond = transferredBytes / elapsed.TotalSeconds;
        if (bytesPerSecond < minTransferRateBytesPerSecond)
            throw new TransferTooSlowException(
                $"CDN transfer is crawling: {bytesPerSecond:0} B/s over {elapsed.TotalSeconds:0} seconds " +
                $"(minimum {minTransferRateBytesPerSecond} B/s); abandoning the connection.");
    }

    private sealed class TransferTooSlowException : TimeoutException
    {
        public TransferTooSlowException(string message)
            : base(message)
        {
        }
    }

    private static async Task<int> ReadWithStallTimeoutAsync(
        Stream input,
        byte[] buffer,
        TimeSpan stallTimeout,
        CancellationToken cancellationToken)
    {
        using var stallCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stallCts.CancelAfter(stallTimeout);
        try
        {
            return await input.ReadAsync(buffer, stallCts.Token);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"CDN download stalled: no data received within {stallTimeout.TotalSeconds:0} seconds.",
                ex);
        }
    }

    private async Task WriteDownloadResponseAsync(
        HttpResponseMessage response,
        string remotePath,
        string localPath,
        long existingLength,
        ContentHasher contentHasher,
        long minTransferRateBytesPerSecond,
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

        // On resume the hash must cover the bytes already on disk before the new ones.
        await contentHasher.EnsureHashedPrefixAsync(localPath, initialBytes, cancellationToken);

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
            contentHasher,
            _readStallTimeout,
            minTransferRateBytesPerSecond,
            _minTransferRateGracePeriod,
            progress,
            cancellationToken);
    }

    public async Task<string?> DownloadChunkAsync(
        string remotePath,
        string localPath,
        long offset,
        long length,
        CancellationToken cancellationToken = default,
        IProgress<long>? progress = null)
    {
        var normalizedRemotePath = NormalizeRemotePath(remotePath);

        var throughputTrips = 0;
        var attempt = 1;
        while (attempt <= MaxDownloadAttempts)
        {
            var minTransferRate = throughputTrips < MaxThroughputRetries ? _minTransferRateBytesPerSecond : 0;
            try
            {
                return await DownloadChunkOnceAsync(
                    normalizedRemotePath,
                    remotePath,
                    localPath,
                    offset,
                    length,
                    minTransferRate,
                    progress,
                    cancellationToken);
            }
            catch (TransferTooSlowException ex) when (
                throughputTrips < MaxThroughputRetries &&
                !cancellationToken.IsCancellationRequested)
            {
                throughputTrips++;
                _logger.LogWarning(
                    ex,
                    "CDN chunk transfer for {Path} at {Offset}+{Length} fell below the minimum rate; reconnecting ({Trip}/{MaxTrips})",
                    remotePath,
                    offset,
                    length,
                    throughputTrips,
                    MaxThroughputRetries);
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
                attempt++;
                await DelayBeforeRetryAsync(cancellationToken);
            }
        }

        return null;
    }

    private async Task<string> DownloadChunkOnceAsync(
        string normalizedRemotePath,
        string remotePath,
        string localPath,
        long offset,
        long length,
        long minTransferRateBytesPerSecond,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, normalizedRemotePath);
        request.Headers.Range = new RangeHeaderValue(offset, offset + length - 1);

        using var response = await SendWithHeadersTimeoutAsync(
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
        using var contentHasher = new ContentHasher();
        await CopyChunkWithProgressAsync(
            responseStream,
            fileStream,
            length,
            contentHasher,
            _readStallTimeout,
            minTransferRateBytesPerSecond,
            _minTransferRateGracePeriod,
            progress,
            cancellationToken);
        return contentHasher.FinalizeHex();
    }

    private static async Task CopyChunkWithProgressAsync(
        Stream input,
        Stream output,
        long length,
        ContentHasher contentHasher,
        TimeSpan readStallTimeout,
        long minTransferRateBytesPerSecond,
        TimeSpan minTransferRateGracePeriod,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        var transferStopwatch = Stopwatch.StartNew();
        long downloaded = 0;

        while (downloaded < length)
        {
            var read = await ReadWithStallTimeoutAsync(input, buffer, readStallTimeout, cancellationToken);
            if (read == 0)
                break;

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            contentHasher.Append(buffer.AsSpan(0, read));
            downloaded += read;
            progress?.Report(Math.Min(downloaded, length));

            if (downloaded < length)
            {
                ThrowIfTransferTooSlow(
                    transferStopwatch,
                    downloaded,
                    minTransferRateBytesPerSecond,
                    minTransferRateGracePeriod);
            }
        }

        if (downloaded != length)
            throw new EndOfStreamException(
                $"CDN chunk ended prematurely: expected {length} bytes, received {downloaded}. " +
                "The download was incomplete and would leave a corrupt file.");
    }

    public async Task<bool> FileExistsAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        using var request = CreateRequest(HttpMethod.Head, NormalizeRemotePath(remotePath));
        using var response = await SendWithHeadersTimeoutAsync(
            request,
            HttpCompletionOption.ResponseContentRead,
            cancellationToken);
        return response.IsSuccessStatusCode;
    }

    public async Task<string> GetFileHashAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        using var request = CreateRequest(HttpMethod.Head, NormalizeRemotePath(remotePath));
        using var response = await SendWithHeadersTimeoutAsync(
            request,
            HttpCompletionOption.ResponseContentRead,
            cancellationToken);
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

            // A chunk/stream that ended before the expected byte count: retry the transfer.
            if (current is EndOfStreamException)
                return true;

            // Headers or mid-stream stall timeouts raised by this class: resume from the
            // bytes already on disk. Checked before walking into the inner
            // OperationCanceledException that triggered the timeout.
            if (current is TimeoutException)
                return true;

            var typeName = current.GetType().FullName;
            if (typeName == "System.Net.Http.HttpIOException")
                return true;

            if (current is IOException or HttpRequestException)
            {
                if (current is HttpRequestException { StatusCode: { } statusCode } &&
                    IsTransientCdnStatus(statusCode))
                {
                    return true;
                }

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

    private static bool IsTransientCdnStatus(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;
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
        ContentHasher contentHasher,
        TimeSpan readStallTimeout,
        long minTransferRateBytesPerSecond,
        TimeSpan minTransferRateGracePeriod,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        var stopwatch = Stopwatch.StartNew();
        var transferStopwatch = Stopwatch.StartNew();
        var downloaded = initialBytes;
        var lastReported = initialBytes;

        while (true)
        {
            var read = await ReadWithStallTimeoutAsync(input, buffer, readStallTimeout, cancellationToken);
            if (read == 0)
                break;

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            contentHasher.Append(buffer.AsSpan(0, read));
            downloaded += read;

            if (totalBytes <= 0 || downloaded < totalBytes)
            {
                ThrowIfTransferTooSlow(
                    transferStopwatch,
                    downloaded - initialBytes,
                    minTransferRateBytesPerSecond,
                    minTransferRateGracePeriod);
            }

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

        if (totalBytes > 0 && downloaded != totalBytes)
            throw new EndOfStreamException(
                $"CDN response for {remotePath} ended prematurely: expected {totalBytes} bytes, received {downloaded}.");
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

    /// <summary>
    ///     All CDN requests prefer HTTP/2: up to 32 parallel chunk transfers multiplex over a
    ///     couple of connections instead of 32+ HTTP/1.1 sockets, and an abandoned transfer
    ///     (stall/throughput watchdog) costs a stream reset instead of a killed TCP connection.
    ///     The connection churn of the 1.1 path has wedged players' NAT/AV network stacks hard
    ///     enough that only a reboot recovered. Falls back to 1.1 when a middlebox can't do h2.
    /// </summary>
    private static HttpRequestMessage CreateRequest(HttpMethod method, string path)
    {
        return new HttpRequestMessage(method, path)
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };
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

    /// <summary>
    ///     Incrementally hashes a file's content as it is downloaded. When a download resumes
    ///     (or restarts after a retry), <see cref="EnsureHashedPrefixAsync" /> re-syncs the
    ///     hash state with whatever prefix is already on disk, so the final digest always
    ///     covers the complete file regardless of how many attempts it took.
    /// </summary>
    private sealed class ContentHasher : IDisposable
    {
        private IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private long _hashedBytes;

        public void Append(ReadOnlySpan<byte> data)
        {
            _hash.AppendData(data);
            _hashedBytes += data.Length;
        }

        public async Task EnsureHashedPrefixAsync(string path, long prefixLength, CancellationToken cancellationToken)
        {
            if (_hashedBytes == prefixLength)
                return;

            _hash.Dispose();
            _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            _hashedBytes = 0;
            if (prefixLength == 0)
                return;

            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                bufferSize: 1024 * 1024,
                useAsync: true);
            var buffer = new byte[1024 * 1024];
            var remaining = prefixLength;
            while (remaining > 0)
            {
                var toRead = (int)Math.Min(buffer.Length, remaining);
                var read = await stream.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken);
                if (read == 0)
                    throw new EndOfStreamException(
                        $"Resume prefix ended prematurely: expected {prefixLength} bytes, file has {prefixLength - remaining}.");

                Append(buffer.AsSpan(0, read));
                remaining -= read;
            }
        }

        public string FinalizeHex()
        {
            return Convert.ToHexString(_hash.GetCurrentHash()).ToLowerInvariant();
        }

        public void Dispose()
        {
            _hash.Dispose();
        }
    }
}
