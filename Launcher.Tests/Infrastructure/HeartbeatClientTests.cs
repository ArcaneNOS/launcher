using System.Net;
using System.Net.Http.Json;
using Launcher.Infrastructure.Auth;
using Launcher.Infrastructure.Settings;
using Launcher.Infrastructure.SystemInfo;
using Microsoft.Extensions.Logging.Abstractions;

namespace Launcher.Tests.Infrastructure;

public sealed class HeartbeatClientTests
{
    [Fact]
    public async Task PulseUsesTheConfiguredApiBasePath()
    {
        var handler = new PulseHandler();
        using var heartbeat = new HeartbeatClient(new HwidService(),
            new LauncherEndpoints(new Uri("https://session.example.test/game/"), null),
            NullLogger<HeartbeatClient>.Instance, new ClientFactory(handler));

        Assert.True(await heartbeat.PulseAsync("test-session"));
        Assert.Equal("https://session.example.test/game/api/session/heartbeat", handler.Endpoint?.AbsoluteUri);
    }

    private sealed class ClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler);
    }

    private sealed class PulseHandler : HttpMessageHandler
    {
        public Uri? Endpoint { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Endpoint = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { valid = true })
            });
        }
    }
}
