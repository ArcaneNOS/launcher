using System.Net;
using System.Text;
using Launcher.Application.Abstractions;
using Launcher.Domain.Settings;
using Launcher.Infrastructure.Auth;
using Launcher.Infrastructure.SystemInfo;

namespace Launcher.Tests.Infrastructure;

public sealed class AuthGatewayTests
{
    [Fact]
    public async Task CreateLinkedAccountUsesWebApiBaseUrl()
    {
        var handler = new CapturingHandler();
        var gateway = new AuthGateway(
            new FakeSettingsRepository(),
            new HwidService(),
            new FakeHttpClientFactory(new HttpClient(handler)));

        var result = await gateway.CreateLinkedAccountAsync("owner-token", "admin_2", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("api.arcanegn.com", handler.RequestedUris.Single().Authority);
        Assert.Equal("https", handler.RequestedUris.Single().Scheme);
        Assert.Equal("/api/auth/linked-account", handler.RequestedUris.Single().AbsolutePath);
    }

    [Fact]
    public async Task GetLinkedAccountUsesWebApiBaseUrl()
    {
        var handler = new CapturingHandler();
        var gateway = new AuthGateway(
            new FakeSettingsRepository(),
            new HwidService(),
            new FakeHttpClientFactory(new HttpClient(handler)));

        var result = await gateway.GetLinkedAccountAsync("owner-token", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("api.arcanegn.com", handler.RequestedUris.Single().Authority);
        Assert.Equal("https", handler.RequestedUris.Single().Scheme);
        Assert.Equal("/api/auth/linked-account/session", handler.RequestedUris.Single().AbsolutePath);
    }

    [Fact]
    public async Task AuthenticateAsyncUsesServerErrorBodyForUnauthorizedLogin()
    {
        var handler = new FixedResponseHandler(
            HttpStatusCode.Unauthorized,
            """{"success":false,"error":"Account is banned"}""");
        var gateway = new AuthGateway(
            new FakeSettingsRepository(),
            new HwidService(),
            new FakeHttpClientFactory(new HttpClient(handler)));

        var result = await gateway.AuthenticateAsync("erwann", "secret", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Auth.AccountBanned", result.ErrorCode);
        Assert.Equal("Account is banned", result.ErrorMessage);
        Assert.Equal("/api/auth/login", handler.RequestedUris.Single().AbsolutePath);
    }

    [Fact]
    public async Task CreateLinkedAccountMapsEmptyUnauthorizedToSessionExpired()
    {
        var handler = new FixedResponseHandler(HttpStatusCode.Unauthorized, string.Empty);
        var gateway = new AuthGateway(
            new FakeSettingsRepository(),
            new HwidService(),
            new FakeHttpClientFactory(new HttpClient(handler)));

        var result = await gateway.CreateLinkedAccountAsync("stale-token", "admin_2", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Auth.SessionExpired", result.ErrorCode);
        Assert.Equal("Your session has expired. Please sign in again.", result.ErrorMessage);
        Assert.Equal("/api/auth/linked-account", handler.RequestedUris.Single().AbsolutePath);
    }

    [Fact]
    public async Task GetLinkedAccountMapsEmptyUnauthorizedToSessionExpired()
    {
        var handler = new FixedResponseHandler(HttpStatusCode.Unauthorized, string.Empty);
        var gateway = new AuthGateway(
            new FakeSettingsRepository(),
            new HwidService(),
            new FakeHttpClientFactory(new HttpClient(handler)));

        var result = await gateway.GetLinkedAccountAsync("stale-token", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Auth.SessionExpired", result.ErrorCode);
        Assert.Equal("Your session has expired. Please sign in again.", result.ErrorMessage);
        Assert.Equal("/api/auth/linked-account/session", handler.RequestedUris.Single().AbsolutePath);
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        public Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(new LauncherSettings());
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

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public List<Uri> RequestedUris { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestedUris.Add(request.RequestUri!);
            var response = new HttpResponseMessage(
                string.Equals(request.RequestUri?.Host, "api.arcanegn.com", StringComparison.OrdinalIgnoreCase)
                    ? HttpStatusCode.OK
                    : HttpStatusCode.NotFound)
            {
                Content = new StringContent(
                    """{"success":true,"token":"linked-token","username":"admin_2","password":"generated","user":{"accountId":8,"accountName":"admin_2"}}""",
                    Encoding.UTF8,
                    "application/json")
            };

            return Task.FromResult(response);
        }
    }

    private sealed class FixedResponseHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;
        private readonly string _body;

        public FixedResponseHandler(HttpStatusCode statusCode, string body)
        {
            _statusCode = statusCode;
            _body = body;
        }

        public List<Uri> RequestedUris { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestedUris.Add(request.RequestUri!);
            var response = new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json")
            };

            return Task.FromResult(response);
        }
    }
}
