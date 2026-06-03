using System.Net;
using Launcher.Application.Abstractions;
using Launcher.Domain.Settings;
using Launcher.Infrastructure.News;
using Launcher.Infrastructure.Settings;
using Microsoft.Extensions.Http;

namespace Launcher.Tests.Infrastructure;

public sealed class NewsServiceTests
{
    [Fact]
    public async Task FetchesStaticCdnManifestAndCachesIt()
    {
        var paths = new FakeAppDataPathProvider();
        var handler = new StaticNewsHandler(HttpStatusCode.OK, """
            {
              "articles": [
                {
                  "title": "Arcane is launching",
                  "summary": "The first Arcane launcher news card is live.",
                  "text": "Arcane is launching soon. Get ready to step into the new server, follow the launch news, and prepare your client from the launcher.",
                  "image": "https://cdn.arcanegn.com/launcher/news/arcane-launching.png"
                }
              ]
            }
            """);
        var service = new NewsService(
            new FakeSettingsRepository(new LauncherSettings
            {
                NewsManifestUrl = "https://cdn.arcanegn.com/launcher/news/news.v1.json",
                NewsApiUrl = "http://localhost:5000"
            }),
            new FakeHttpClientFactory(new HttpClient(handler)),
            paths);

        var articles = await service.GetLatestNewsAsync(4);

        Assert.Equal("https://cdn.arcanegn.com/launcher/news/news.v1.json", handler.RequestedUris.Single());
        var article = Assert.Single(articles);
        Assert.Equal("Arcane is launching", article.Title);
        Assert.Equal("https://cdn.arcanegn.com/launcher/news/arcane-launching.png", article.Image);
        Assert.True(File.Exists(Path.Combine(paths.ArcaneLauncherFolder, "news-cache.json")));
    }

    [Fact]
    public async Task ReturnsCachedNewsWhenStaticManifestFails()
    {
        var paths = new FakeAppDataPathProvider();
        Directory.CreateDirectory(paths.ArcaneLauncherFolder);
        await File.WriteAllTextAsync(Path.Combine(paths.ArcaneLauncherFolder, "news-cache.json"), """
            {
              "articles": [
                {
                  "title": "Cached launch news",
                  "summary": "Cached",
                  "text": "Cached news stays visible when CDN news is unavailable.",
                  "image": "https://cdn.arcanegn.com/launcher/news/arcane-launching.png"
                }
              ]
            }
            """);
        var service = new NewsService(
            new FakeSettingsRepository(new LauncherSettings
            {
                NewsManifestUrl = "https://cdn.arcanegn.com/launcher/news/news.v1.json",
                NewsApiUrl = "http://localhost:5000"
            }),
            new FakeHttpClientFactory(new HttpClient(new StaticNewsHandler(HttpStatusCode.NotFound))),
            paths);

        var articles = await service.GetLatestNewsAsync(4);

        var article = Assert.Single(articles);
        Assert.Equal("Cached launch news", article.Title);
    }

    [Fact]
    public async Task ReturnsSampleArticlesWhenNoBackendEndpointResponds()
    {
        var service = new NewsService(
            new FakeSettingsRepository(),
            new FakeHttpClientFactory(new HttpClient(new NotFoundHandler())),
            new FakeAppDataPathProvider());

        var articles = await service.GetLatestNewsAsync(4);

        Assert.NotEmpty(articles);
        Assert.All(articles, article =>
        {
            Assert.False(string.IsNullOrWhiteSpace(article.Title));
            Assert.False(string.IsNullOrWhiteSpace(article.Text));
            Assert.StartsWith("/images/", article.Image);
        });
    }

    [Fact]
    public async Task UsesNewsApiUrlWithoutWaitingOnAuthServerFallback()
    {
        var handler = new CapturingNotFoundHandler();
        var service = new NewsService(
            new FakeSettingsRepository(new LauncherSettings
            {
                NewsManifestUrl = string.Empty,
                NewsApiUrl = "http://localhost:5000",
                AuthServerUrl = "http://localhost:6000"
            }),
            new FakeHttpClientFactory(new HttpClient(handler)),
            new FakeAppDataPathProvider());

        await service.GetLatestNewsAsync(4);

        Assert.Single(handler.RequestedHosts);
        Assert.Equal("localhost:5000", handler.RequestedHosts[0]);
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        private readonly LauncherSettings _settings;

        public FakeSettingsRepository()
            : this(new LauncherSettings
            {
                NewsApiUrl = "http://localhost:5000",
                AuthServerUrl = "http://localhost:6000"
            })
        {
        }

        public FakeSettingsRepository(LauncherSettings settings)
        {
            _settings = settings;
        }

        public Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(_settings);
        }

        public Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class FakeHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;

        public FakeHttpClientFactory(HttpClient client)
        {
            _client = client;
        }

        public HttpClient CreateClient(string name)
        {
            return _client;
        }
    }

    private sealed class NotFoundHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class CapturingNotFoundHandler : HttpMessageHandler
    {
        public List<string> RequestedHosts { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestedHosts.Add(request.RequestUri?.Authority ?? string.Empty);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class StaticNewsHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;
        private readonly string _content;

        public StaticNewsHandler(HttpStatusCode statusCode, string content = "")
        {
            _statusCode = statusCode;
            _content = content;
        }

        public List<string> RequestedUris { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestedUris.Add(request.RequestUri?.ToString() ?? string.Empty);
            return Task.FromResult(new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_content)
            });
        }
    }

    private sealed class FakeAppDataPathProvider : IAppDataPathProvider
    {
        public FakeAppDataPathProvider()
        {
            var root = Path.Combine(Path.GetTempPath(), "ArcaneLauncherNewsTests", Guid.NewGuid().ToString("N"));
            ArcaneLauncherFolder = Path.Combine(root, "Arcane", "Launcher");
            LegacyLauncherFolder = Path.Combine(root, "MythicTale", "Launcher");
        }

        public string ArcaneLauncherFolder { get; }
        public string LegacyLauncherFolder { get; }
    }
}
