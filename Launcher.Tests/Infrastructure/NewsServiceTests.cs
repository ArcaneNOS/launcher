using System.Net;
using Launcher.Application.Abstractions;
using Launcher.Domain.Settings;
using Launcher.Infrastructure.News;
using Microsoft.Extensions.Http;

namespace Launcher.Tests.Infrastructure;

public sealed class NewsServiceTests
{
    [Fact]
    public async Task ReturnsSampleArticlesWhenNoBackendEndpointResponds()
    {
        var service = new NewsService(
            new FakeSettingsRepository(),
            new FakeHttpClientFactory(new HttpClient(new NotFoundHandler())));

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
            new FakeSettingsRepository(),
            new FakeHttpClientFactory(new HttpClient(handler)));

        await service.GetLatestNewsAsync(4);

        Assert.Single(handler.RequestedHosts);
        Assert.Equal("localhost:5000", handler.RequestedHosts[0]);
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        public Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(new LauncherSettings
            {
                NewsApiUrl = "http://localhost:5000",
                AuthServerUrl = "http://localhost:6000"
            });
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
}
