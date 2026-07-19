using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Launcher.Infrastructure.Storage;

namespace Launcher.Tests.Infrastructure;

public sealed class CdnCloudStorageTests : IDisposable
{
    private readonly string _tempPath = Path.Combine(
        Path.GetTempPath(),
        "ArcaneCdnCloudStorageTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task GetManifestAsyncFetchesManifestFromCdnWithoutStorageCredentials()
    {
        ClearStorageEnvironment();
        using var handler = new RecordingHandler(_ => JsonResponse(
            """
            {
              "version": "2026.05.24.2",
              "releaseDate": "2026-05-24T12:00:00+02:00",
              "patchNotes": "cdn",
              "totalSize": 3,
              "files": [
                { "path": "game.dat", "hash": "abc", "size": 3, "chunks": [] }
              ]
            }
            """));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        var manifest = await storage.GetManifestAsync(CancellationToken.None);

        Assert.NotNull(manifest);
        Assert.Equal("2026.05.24.2", manifest.Version);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://cdn.arcanegn.com/manifest.json", request.RequestUri?.ToString());
        Assert.Null(request.Headers.Authorization);
    }

    [Fact]
    public async Task GetManifestAsyncReportsStatusAndUrlWhenCdnManifestFails()
    {
        ClearStorageEnvironment();
        using var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            ReasonPhrase = "Not Found"
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(
            () => storage.GetManifestAsync(CancellationToken.None));

        Assert.Contains("manifest.json", ex.Message);
        Assert.Contains("404", ex.Message);
        Assert.Contains("https://cdn.arcanegn.com/manifest.json", ex.Message);
    }

    [Fact]
    public async Task GetManifestAsyncRetriesTransientCdnFailuresBeforeSucceeding()
    {
        ClearStorageEnvironment();
        var attempts = 0;
        using var handler = new RecordingHandler(_ => ++attempts <= 2
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : JsonResponse(
                """
                {
                  "version": "2026.05.24.2",
                  "releaseDate": "2026-05-24T12:00:00+02:00",
                  "patchNotes": "cdn",
                  "totalSize": 3,
                  "files": [
                    { "path": "game.dat", "hash": "abc", "size": 3, "chunks": [] }
                  ]
                }
                """));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        var manifest = await storage.GetManifestAsync(CancellationToken.None);

        Assert.NotNull(manifest);
        Assert.Equal("2026.05.24.2", manifest.Version);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task GetManifestAsyncDoesNotRetryNonTransientFailures()
    {
        ClearStorageEnvironment();
        using var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            ReasonPhrase = "Not Found"
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => storage.GetManifestAsync(CancellationToken.None));

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task DownloadFileAsyncStreamsFileFromCdnPathWithoutStorageCredentials()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "nested", "file.dat");
        var payload = Encoding.UTF8.GetBytes("abc");
        using var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload)
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        var contentHash = await storage.DownloadFileAsync("client/nested/file.dat", destination, cancellationToken: CancellationToken.None);

        Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
        Assert.Null(contentHash);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://cdn.arcanegn.com/client/nested/file.dat", request.RequestUri?.ToString());
        Assert.Null(request.Headers.Authorization);
    }

    [Fact]
    public async Task DownloadFileAsyncResumesPartialLocalFileWithRangeRequest()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        await File.WriteAllTextAsync(destination, "ab");
        using var handler = new RecordingHandler(request =>
        {
            var range = Assert.Single(request.Headers.Range?.Ranges ?? []);
            Assert.Equal(2, range.From);
            Assert.Null(range.To);

            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("cde"))
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(2, 4, 5);
            return response;
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);
        var progressEvents = new List<Launcher.Domain.Downloads.DownloadProgress>();

        var contentHash = await storage.DownloadFileAsync(
            "client/file.dat",
            destination,
            new Progress<Launcher.Domain.Downloads.DownloadProgress>(progressEvents.Add),
            CancellationToken.None);

        Assert.Equal("abcde", await File.ReadAllTextAsync(destination));
        Assert.Equal(5, progressEvents.Last().BytesDownloaded);
        Assert.Equal(5, progressEvents.Last().TotalBytes);
        Assert.Null(contentHash);
    }

    [Fact]
    public async Task DownloadFileAsyncRestartsWhenResumeResponseHasNoContentRange()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        await File.WriteAllTextAsync(destination, "ab");
        var requestCount = 0;
        using var handler = new RecordingHandler(request =>
        {
            requestCount++;
            if (requestCount == 1)
            {
                var range = Assert.Single(request.Headers.Range?.Ranges ?? []);
                Assert.Equal(2, range.From);
                Assert.Null(range.To);

                var malformedResume = new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(Encoding.UTF8.GetBytes("abcde"))
                };
                return malformedResume;
            }

            Assert.Null(request.Headers.Range);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("abcde"))
            };
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        await storage.DownloadFileAsync("client/file.dat", destination, cancellationToken: CancellationToken.None);

        Assert.Equal("abcde", await File.ReadAllTextAsync(destination));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task DownloadFileAsyncRestartsWhenResumeRangeOmitsTotalLength()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        await File.WriteAllTextAsync(destination, "ab");
        var requestCount = 0;
        using var handler = new RecordingHandler(request =>
        {
            requestCount++;
            if (requestCount == 1)
            {
                var range = Assert.Single(request.Headers.Range?.Ranges ?? []);
                Assert.Equal(2, range.From);
                Assert.Null(range.To);

                var malformedResume = new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(Encoding.UTF8.GetBytes("abcde"))
                };
                malformedResume.Content.Headers.ContentRange = new ContentRangeHeaderValue(2, 6);
                return malformedResume;
            }

            Assert.Null(request.Headers.Range);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("abcde"))
            };
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        await storage.DownloadFileAsync("client/file.dat", destination, cancellationToken: CancellationToken.None);

        Assert.Equal("abcde", await File.ReadAllTextAsync(destination));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task DownloadFileAsyncRetriesPrematureResponseAndResumesPartialBytes()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        var requestCount = 0;
        using var handler = new RecordingHandler(request =>
        {
            requestCount++;
            if (requestCount == 1)
            {
                Assert.Null(request.Headers.Range);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new InterruptingContent(
                        Encoding.UTF8.GetBytes("ab"),
                        5)
                };
            }

            var range = Assert.Single(request.Headers.Range?.Ranges ?? []);
            Assert.Equal(2, range.From);
            Assert.Null(range.To);
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("cde"))
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(2, 4, 5);
            return response;
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        var contentHash = await storage.DownloadFileAsync("client/file.dat", destination, cancellationToken: CancellationToken.None);

        Assert.Equal("abcde", await File.ReadAllTextAsync(destination));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Null(contentHash);
    }

    [Fact]
    public async Task DownloadFileAsyncDowngradesToHttp11AfterHttp2ProtocolResetAndResumesPartialBytes()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        var requestCount = 0;
        using var handler = new RecordingHandler(request =>
        {
            requestCount++;
            if (requestCount == 1)
            {
                Assert.Equal(HttpVersion.Version20, request.Version);
                Assert.Equal(HttpVersionPolicy.RequestVersionOrLower, request.VersionPolicy);
                Assert.Null(request.Headers.Range);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new HttpProtocolResetContent(
                        Encoding.UTF8.GetBytes("ab"),
                        declaredLength: 5)
                };
            }

            Assert.Equal(HttpVersion.Version11, request.Version);
            Assert.Equal(HttpVersionPolicy.RequestVersionExact, request.VersionPolicy);
            var range = Assert.Single(request.Headers.Range?.Ranges ?? []);
            Assert.Equal(2, range.From);
            Assert.Null(range.To);
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("cde"))
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(2, 4, 5);
            return response;
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        await storage.DownloadFileAsync("client/file.dat", destination, cancellationToken: CancellationToken.None);

        Assert.Equal("abcde", await File.ReadAllTextAsync(destination));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task DownloadFileAsyncRetriesAndResumesWhenResponseStreamStalls()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        var requestCount = 0;
        using var handler = new RecordingHandler(request =>
        {
            requestCount++;
            if (requestCount == 1)
            {
                Assert.Null(request.Headers.Range);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StallingContent(
                        Encoding.UTF8.GetBytes("ab"),
                        5)
                };
            }

            var range = Assert.Single(request.Headers.Range?.Ranges ?? []);
            Assert.Equal(2, range.From);
            Assert.Null(range.To);
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("cde"))
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(2, 4, 5);
            return response;
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient, readStallTimeout: TimeSpan.FromMilliseconds(100));

        await storage.DownloadFileAsync("client/file.dat", destination, cancellationToken: CancellationToken.None);

        Assert.Equal("abcde", await File.ReadAllTextAsync(destination));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task DownloadFileAsyncRetriesWhenResponseHeadersNeverArrive()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        var requestCount = 0;
        using var handler = new AsyncRecordingHandler(async (request, cancellationToken) =>
        {
            requestCount++;
            if (requestCount == 1)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("abc"))
            };
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient, responseHeadersTimeout: TimeSpan.FromMilliseconds(100));

        await storage.DownloadFileAsync("client/file.dat", destination, cancellationToken: CancellationToken.None);

        Assert.Equal("abc", await File.ReadAllTextAsync(destination));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task DownloadFileAsyncRetriesTransientCdnStatus()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        var requestCount = 0;
        using var handler = new RecordingHandler(_ =>
        {
            requestCount++;
            return requestCount == 1
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    ReasonPhrase = "Service Unavailable"
                }
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Encoding.UTF8.GetBytes("abc"))
                };
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        await storage.DownloadFileAsync("client/file.dat", destination, cancellationToken: CancellationToken.None);

        Assert.Equal("abc", await File.ReadAllTextAsync(destination));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task DownloadFileAsyncRestartsWhenCdnRejectsResumeRangeAsBadRequest()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        await File.WriteAllTextAsync(destination, "stale-partial");
        var requestCount = 0;
        using var handler = new RecordingHandler(request =>
        {
            requestCount++;
            if (requestCount == 1)
            {
                var range = Assert.Single(request.Headers.Range?.Ranges ?? []);
                Assert.Equal("stale-partial".Length, range.From);
                Assert.Null(range.To);
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    ReasonPhrase = "Bad Request"
                };
            }

            Assert.Null(request.Headers.Range);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("fresh"))
            };
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        var contentHash = await storage.DownloadFileAsync("client/file.dat", destination, cancellationToken: CancellationToken.None);

        Assert.Equal("fresh", await File.ReadAllTextAsync(destination));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Null(contentHash);
    }

    [Fact]
    public async Task DownloadFileAsyncReconnectsAndResumesWhenTransferCrawlsBelowMinimumRate()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        var payload = Encoding.UTF8.GetBytes("abcdefghij");
        var requestCount = 0;
        using var handler = new RecordingHandler(request =>
        {
            requestCount++;
            if (requestCount == 1)
            {
                Assert.Null(request.Headers.Range);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new TricklingContent(payload, fastBytes: 2)
                };
            }

            // The retry resumes from wherever the crawling attempt got to.
            var range = Assert.Single(request.Headers.Range?.Ranges ?? []);
            var from = (int)(range.From ?? 0);
            Assert.True(from >= 2, $"Expected resume past the fast prefix, got {from}.");
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(payload[from..])
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, payload.Length - 1, payload.Length);
            return response;
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(
            httpClient,
            minTransferRateBytesPerSecond: 1_000_000,
            minTransferRateGracePeriod: TimeSpan.FromMilliseconds(100));

        var contentHash = await storage.DownloadFileAsync("client/file.dat", destination, cancellationToken: CancellationToken.None);

        Assert.Equal("abcdefghij", await File.ReadAllTextAsync(destination));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Null(contentHash);
    }

    [Fact]
    public async Task DownloadFileAsyncStopsEnforcingMinimumRateAfterRepeatedCrawls()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        var payload = Encoding.UTF8.GetBytes("abcdefghij");
        using var handler = new RecordingHandler(request =>
        {
            var from = (int)(request.Headers.Range?.Ranges.SingleOrDefault()?.From ?? 0);
            // Every response crawls; a launcher that hard-fails here would lock out users on
            // genuinely slow connections.
            var response = new HttpResponseMessage(from == 0 ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
            {
                Content = new TricklingContent(payload[from..], fastBytes: 0)
            };
            if (from > 0)
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, payload.Length - 1, payload.Length);
            return response;
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(
            httpClient,
            minTransferRateBytesPerSecond: 1_000_000,
            minTransferRateGracePeriod: TimeSpan.FromMilliseconds(75));

        var contentHash = await storage.DownloadFileAsync("client/file.dat", destination, cancellationToken: CancellationToken.None);

        Assert.Equal("abcdefghij", await File.ReadAllTextAsync(destination));
        Assert.Null(contentHash);
        // 1 initial attempt + at most 4 throughput reconnects; the final attempt crawls to
        // completion with the watchdog disabled instead of failing the download.
        Assert.InRange(handler.Requests.Count, 2, 5);
    }

    [Fact]
    public async Task DownloadChunkAsyncRetriesWhenChunkTransferCrawlsBelowMinimumRate()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        var requestCount = 0;
        using var handler = new RecordingHandler(request =>
        {
            requestCount++;
            var range = Assert.Single(request.Headers.Range?.Ranges ?? []);
            Assert.Equal(0, range.From);
            Assert.Equal(9, range.To);

            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = requestCount == 1
                    ? new TricklingContent(Encoding.UTF8.GetBytes("abcdefghij"), fastBytes: 1)
                    : new ByteArrayContent(Encoding.UTF8.GetBytes("abcdefghij"))
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 9, 10);
            return response;
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(
            httpClient,
            minTransferRateBytesPerSecond: 1_000_000,
            minTransferRateGracePeriod: TimeSpan.FromMilliseconds(100));

        await storage.DownloadChunkAsync("client/file.dat", destination, 0, 10, CancellationToken.None);

        Assert.Equal("abcdefghij", await File.ReadAllTextAsync(destination));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task DownloadChunkAsyncRetriesTransientCdnStatus()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        var requestCount = 0;
        using var handler = new RecordingHandler(_ =>
        {
            requestCount++;
            return requestCount == 1
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    ReasonPhrase = "Service Unavailable"
                }
                : new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(Encoding.UTF8.GetBytes("abc"))
                };
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        await storage.DownloadChunkAsync("client/file.dat", destination, 0, 3, CancellationToken.None);

        Assert.Equal("abc", await File.ReadAllTextAsync(destination));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task DownloadChunkAsyncWritesExactRangeWithoutHashingIt()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        using var handler = new RecordingHandler(request =>
        {
            var range = Assert.Single(request.Headers.Range?.Ranges ?? []);
            Assert.Equal(1, range.From);
            Assert.Equal(3, range.To);

            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("bcd"))
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(1, 3, 5);
            return response;
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        var chunkHash = await storage.DownloadChunkAsync(
            "client/file.dat",
            destination,
            1,
            3,
            CancellationToken.None);

        Assert.Equal("bcd", Encoding.UTF8.GetString((await File.ReadAllBytesAsync(destination)).AsSpan(1, 3)));
        Assert.Null(chunkHash);
    }

    [Fact]
    public async Task DownloadFileAsyncReportsStatusAndUrlWhenCdnFileFails()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        using var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            ReasonPhrase = "Forbidden"
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(
            () => storage.DownloadFileAsync(
                "client/nested/file.dat",
                Path.Combine(_tempPath, "nested", "file.dat"),
                cancellationToken: CancellationToken.None));

        Assert.Contains("client/nested/file.dat", ex.Message);
        Assert.Contains("403", ex.Message);
        Assert.Contains("https://cdn.arcanegn.com/client/nested/file.dat", ex.Message);
    }

    [Fact]
    public async Task DownloadChunkAsyncRejectsFullResponseThatIgnoredRangeRequest()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        using var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes("whole-file"))
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(
            () => storage.DownloadChunkAsync(
                "client/file.dat",
                Path.Combine(_tempPath, "file.dat"),
                2,
                3,
                CancellationToken.None));

        Assert.Contains("HTTP 206", ex.Message);
        var request = Assert.Single(handler.Requests);
        var range = Assert.Single(request.Headers.Range?.Ranges ?? []);
        Assert.Equal(2, range.From);
        Assert.Equal(4, range.To);
    }

    [Fact]
    public async Task DownloadChunkAsyncRetriesPrematureResponseForSameRange()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        var requestCount = 0;
        using var handler = new RecordingHandler(request =>
        {
            requestCount++;
            var range = Assert.Single(request.Headers.Range?.Ranges ?? []);
            Assert.Equal(3, range.From);
            Assert.Equal(5, range.To);

            if (requestCount == 1)
            {
                var interrupted = new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new InterruptingContent(
                        Encoding.UTF8.GetBytes("X"),
                        3)
                };
                interrupted.Content.Headers.ContentRange = new ContentRangeHeaderValue(3, 5, 9);
                return interrupted;
            }

            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("XYZ"))
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(3, 5, 9);
            return response;
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        await storage.DownloadChunkAsync(
            "client/file.dat",
            destination,
            3,
            3,
            CancellationToken.None);

        var bytes = await File.ReadAllBytesAsync(destination);
        Assert.Equal(6, bytes.Length);
        Assert.Equal("XYZ", Encoding.UTF8.GetString(bytes.AsSpan(3, 3)));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task DownloadChunkAsyncAllowsParallelWritesToDifferentRangesOfSameFile()
    {
        ClearStorageEnvironment();
        Directory.CreateDirectory(_tempPath);
        var destination = Path.Combine(_tempPath, "file.dat");
        using var handler = new RecordingHandler(request =>
        {
            var range = Assert.Single(request.Headers.Range?.Ranges ?? []);
            var from = range.From ?? 0;
            var payload = from == 0
                ? Encoding.UTF8.GetBytes("abc")
                : Encoding.UTF8.GetBytes("def");
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new SlowByteArrayContent(payload)
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, from + payload.Length - 1, 6);
            return response;
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://cdn.arcanegn.com/") };
        var storage = new CdnCloudStorage(httpClient);

        await Task.WhenAll(
            storage.DownloadChunkAsync("client/file.dat", destination, 0, 3, CancellationToken.None),
            storage.DownloadChunkAsync("client/file.dat", destination, 3, 3, CancellationToken.None));

        Assert.Equal("abcdef", await File.ReadAllTextAsync(destination));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempPath))
            Directory.Delete(_tempPath, true);
    }

    private static HttpResponseMessage JsonResponse(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private static void ClearStorageEnvironment()
    {
        Environment.SetEnvironmentVariable("ARCANE_B2_ENDPOINT_URL", null);
        Environment.SetEnvironmentVariable("ARCANE_B2_BUCKET_NAME", null);
        Environment.SetEnvironmentVariable("ARCANE_B2_ACCESS_KEY_ID", null);
        Environment.SetEnvironmentVariable("ARCANE_B2_SECRET_ACCESS_KEY", null);
        Environment.SetEnvironmentVariable("ARCANE_B2_CDN_BASE_URL", null);
        Environment.SetEnvironmentVariable("ARCANE_CDN_BASE_URL", null);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
        {
            _respond = respond;
        }

        public List<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_respond(request));
        }
    }

    private sealed class AsyncRecordingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;

        public AsyncRecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        {
            _respond = respond;
        }

        public List<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return _respond(request, cancellationToken);
        }
    }

    /// <summary>
    ///     Simulates a degraded connection: up to <c>fastBytes</c> arrive immediately, then
    ///     one byte every 25 ms — alive enough to dodge the stall timeout, but far below any
    ///     reasonable transfer rate.
    /// </summary>
    private sealed class TricklingContent : HttpContent
    {
        private readonly byte[] _payload;
        private readonly int _fastBytes;

        public TricklingContent(byte[] payload, int fastBytes)
        {
            _payload = payload;
            _fastBytes = fastBytes;
            Headers.ContentLength = payload.Length;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            throw new NotSupportedException();
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _payload.Length;
            return true;
        }

        protected override Task<Stream> CreateContentReadStreamAsync()
        {
            return Task.FromResult<Stream>(new TricklingStream(_payload, _fastBytes));
        }
    }

    private sealed class TricklingStream : Stream
    {
        private readonly byte[] _payload;
        private readonly int _fastBytes;
        private int _position;

        public TricklingStream(byte[] payload, int fastBytes)
        {
            _payload = payload;
            _fastBytes = fastBytes;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _payload.Length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position >= _payload.Length)
                return 0;

            if (_position < _fastBytes)
            {
                var read = Math.Min(buffer.Length, _fastBytes - _position);
                _payload.AsMemory(_position, read).CopyTo(buffer);
                _position += read;
                return read;
            }

            await Task.Delay(25, cancellationToken);
            buffer.Span[0] = _payload[_position++];
            return 1;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class StallingContent : HttpContent
    {
        private readonly byte[] _bytesBeforeStall;
        private readonly long _declaredLength;

        public StallingContent(byte[] bytesBeforeStall, long declaredLength)
        {
            _bytesBeforeStall = bytesBeforeStall;
            _declaredLength = declaredLength;
            Headers.ContentLength = declaredLength;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            throw new NotSupportedException();
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _declaredLength;
            return true;
        }

        protected override Task<Stream> CreateContentReadStreamAsync()
        {
            return Task.FromResult<Stream>(new StallingStream(_bytesBeforeStall));
        }
    }

    private sealed class StallingStream : Stream
    {
        private readonly byte[] _bytesBeforeStall;
        private int _position;

        public StallingStream(byte[] bytesBeforeStall)
        {
            _bytesBeforeStall = bytesBeforeStall;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _bytesBeforeStall.Length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position < _bytesBeforeStall.Length)
            {
                var read = Math.Min(buffer.Length, _bytesBeforeStall.Length - _position);
                _bytesBeforeStall.AsMemory(_position, read).CopyTo(buffer);
                _position += read;
                return read;
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class HttpProtocolResetContent : HttpContent
    {
        private readonly byte[] _bytesBeforeFailure;
        private readonly long _declaredLength;

        public HttpProtocolResetContent(byte[] bytesBeforeFailure, long declaredLength)
        {
            _bytesBeforeFailure = bytesBeforeFailure;
            _declaredLength = declaredLength;
            Headers.ContentLength = declaredLength;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            throw new NotSupportedException();
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _declaredLength;
            return true;
        }

        protected override Task<Stream> CreateContentReadStreamAsync()
        {
            return Task.FromResult<Stream>(new HttpProtocolResetStream(_bytesBeforeFailure));
        }
    }

    private sealed class HttpProtocolResetStream : Stream
    {
        private readonly byte[] _bytesBeforeFailure;
        private int _position;
        private bool _failed;

        public HttpProtocolResetStream(byte[] bytesBeforeFailure)
        {
            _bytesBeforeFailure = bytesBeforeFailure;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _bytesBeforeFailure.Length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            if (_position < _bytesBeforeFailure.Length)
            {
                var read = Math.Min(buffer.Length, _bytesBeforeFailure.Length - _position);
                _bytesBeforeFailure.AsMemory(_position, read).CopyTo(buffer);
                _position += read;
                return ValueTask.FromResult(read);
            }

            if (!_failed)
            {
                _failed = true;
                throw new HttpIOException(
                    HttpRequestError.HttpProtocolError,
                    "The HTTP/2 server reset the stream. HTTP/2 error code 'INTERNAL_ERROR' (0x2). (HttpProtocolError)");
            }

            return ValueTask.FromResult(0);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class InterruptingContent : HttpContent
    {
        private readonly byte[] _bytesBeforeFailure;
        private readonly long _declaredLength;

        public InterruptingContent(byte[] bytesBeforeFailure, long declaredLength)
        {
            _bytesBeforeFailure = bytesBeforeFailure;
            _declaredLength = declaredLength;
            Headers.ContentLength = declaredLength;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            throw new NotSupportedException();
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _declaredLength;
            return true;
        }

        protected override Task<Stream> CreateContentReadStreamAsync()
        {
            return Task.FromResult<Stream>(new InterruptingStream(_bytesBeforeFailure));
        }
    }

    private sealed class SlowByteArrayContent : HttpContent
    {
        private readonly byte[] _bytes;

        public SlowByteArrayContent(byte[] bytes)
        {
            _bytes = bytes;
            Headers.ContentLength = bytes.Length;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            throw new NotSupportedException();
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _bytes.Length;
            return true;
        }

        protected override Task<Stream> CreateContentReadStreamAsync()
        {
            return Task.FromResult<Stream>(new SlowReadStream(_bytes));
        }
    }

    private sealed class SlowReadStream : Stream
    {
        private readonly byte[] _bytes;
        private int _position;

        public SlowReadStream(byte[] bytes)
        {
            _bytes = bytes;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _bytes.Length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position >= _bytes.Length)
                return 0;

            Thread.Sleep(25);
            buffer[offset] = _bytes[_position++];
            return 1;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position >= _bytes.Length)
                return 0;

            await Task.Delay(25, cancellationToken);
            buffer.Span[0] = _bytes[_position++];
            return 1;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class InterruptingStream : Stream
    {
        private readonly byte[] _bytesBeforeFailure;
        private int _position;
        private bool _failed;

        public InterruptingStream(byte[] bytesBeforeFailure)
        {
            _bytesBeforeFailure = bytesBeforeFailure;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _bytesBeforeFailure.Length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position < _bytesBeforeFailure.Length)
            {
                var read = Math.Min(count, _bytesBeforeFailure.Length - _position);
                Array.Copy(_bytesBeforeFailure, _position, buffer, offset, read);
                _position += read;
                return read;
            }

            if (!_failed)
            {
                _failed = true;
                throw new IOException("The response ended prematurely. (ResponseEnded)");
            }

            return 0;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position < _bytesBeforeFailure.Length)
            {
                var read = Math.Min(buffer.Length, _bytesBeforeFailure.Length - _position);
                _bytesBeforeFailure.AsMemory(_position, read).CopyTo(buffer);
                _position += read;
                return ValueTask.FromResult(read);
            }

            if (!_failed)
            {
                _failed = true;
                throw new IOException("The response ended prematurely. (ResponseEnded)");
            }

            return ValueTask.FromResult(0);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }
}
