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

        await storage.DownloadFileAsync("client/nested/file.dat", destination, cancellationToken: CancellationToken.None);

        Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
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

        await storage.DownloadFileAsync(
            "client/file.dat",
            destination,
            new Progress<Launcher.Domain.Downloads.DownloadProgress>(progressEvents.Add),
            CancellationToken.None);

        Assert.Equal("abcde", await File.ReadAllTextAsync(destination));
        Assert.Equal(5, progressEvents.Last().BytesDownloaded);
        Assert.Equal(5, progressEvents.Last().TotalBytes);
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
}
