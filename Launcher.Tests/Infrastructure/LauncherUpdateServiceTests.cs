using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Launcher.Infrastructure.Updates;
using Microsoft.Extensions.Logging.Abstractions;

namespace Launcher.Tests.Infrastructure;

public sealed class LauncherUpdateServiceTests : IDisposable
{
    private const string FeedEnvironmentVariable = "ARCANE_LAUNCHER_UPDATE_FEED_URL";
    private readonly string? _originalFeed = Environment.GetEnvironmentVariable(FeedEnvironmentVariable);
    private string? _packagePath;

    [Fact]
    public async Task DownloadsNewLauncherPackageOnlyAfterSizeAndSha256MatchFeed()
    {
        var package = Encoding.UTF8.GetBytes("launcher update package");
        var hash = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant();
        _packagePath = GetPackagePath(hash);
        var feed = $$"""
                     {
                       "version": "999.0.0",
                       "packageUrl": "http://127.0.0.1/package.zip?v={{hash}}",
                       "packageSha256": "{{hash}}",
                       "packageSize": {{package.Length}}
                     }
                     """;
        TryDelete(_packagePath);
        TryDelete(_packagePath + ".partial");
        Environment.SetEnvironmentVariable(FeedEnvironmentVariable, "http://127.0.0.1/latest.json");
        var handler = new UpdateHandler(feed, package);
        var service = new LauncherUpdateService(
            new FakeHttpClientFactory(handler),
            NullLogger<LauncherUpdateService>.Instance);
        var updateDownloaded = false;
        service.UpdateDownloaded += (_, _) => updateDownloaded = true;

        Assert.True(await service.CheckForUpdatesAsync(CancellationToken.None));
        await service.DownloadUpdateAsync(cancellationToken: CancellationToken.None);

        Assert.True(updateDownloaded);
        Assert.Equal(package, await File.ReadAllBytesAsync(_packagePath));
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task ResumesInterruptedLauncherPackageFromExistingPartialBytes()
    {
        var package = Encoding.UTF8.GetBytes("launcher package that resumes");
        var hash = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant();
        _packagePath = GetPackagePath(hash);
        var partialPath = _packagePath + ".partial";
        TryDelete(_packagePath);
        TryDelete(partialPath);
        Directory.CreateDirectory(Path.GetDirectoryName(partialPath)!);
        const int prefixLength = 9;
        await File.WriteAllBytesAsync(partialPath, package[..prefixLength]);
        var feed = $$"""
                     {
                       "version": "999.0.0",
                       "packageUrl": "http://127.0.0.1/package.zip?v={{hash}}",
                       "packageSha256": "{{hash}}",
                       "packageSize": {{package.Length}}
                     }
                     """;
        Environment.SetEnvironmentVariable(FeedEnvironmentVariable, "http://127.0.0.1/latest.json");
        var handler = new UpdateHandler(feed, package);
        var service = new LauncherUpdateService(
            new FakeHttpClientFactory(handler),
            NullLogger<LauncherUpdateService>.Instance);

        Assert.True(await service.CheckForUpdatesAsync(CancellationToken.None));
        await service.DownloadUpdateAsync(cancellationToken: CancellationToken.None);

        Assert.Equal(prefixLength, handler.LastRangeFrom);
        Assert.Equal(package, await File.ReadAllBytesAsync(_packagePath));
        Assert.False(File.Exists(partialPath));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(FeedEnvironmentVariable, _originalFeed);
        if (_packagePath is not null)
        {
            TryDelete(_packagePath);
            TryDelete(_packagePath + ".partial");
        }
    }

    private static string GetPackagePath(string hash) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Arcane",
        "Launcher",
        "updates",
        $"ArcaneLauncher-999.0.0-win-x64-{hash[..16]}.zip");

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }

    private sealed class FakeHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class UpdateHandler(string feed, byte[] package) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        public long? LastRangeFrom { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            var response = request.RequestUri?.AbsolutePath switch
            {
                "/latest.json" => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(feed, Encoding.UTF8, "application/json")
                },
                "/package.zip" => CreatePackageResponse(request),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
            return Task.FromResult(response);
        }

        private HttpResponseMessage CreatePackageResponse(HttpRequestMessage request)
        {
            var from = request.Headers.Range?.Ranges.Single().From;
            if (!from.HasValue)
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(package) };

            LastRangeFrom = from;
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(package[(int)from.Value..])
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(
                from.Value,
                package.Length - 1,
                package.Length);
            return response;
        }
    }
}
