using Launcher.Infrastructure.Gameforge;

namespace Launcher.Tests.Infrastructure;

public sealed class GameforgeSessionRegistryTests
{
    [Fact]
    public void JsonRpcHandlerRoutesAuthorizationCodeByInitializedSession()
    {
        var registry = new GameforgeSessionRegistry();
        registry.Register(new GameforgeSessionInfo("session-a", "Alpha", "token-a"));
        registry.Register(new GameforgeSessionInfo("session-b", "Beta", "token-b"));
        var handler = new GameforgeJsonRpcHandler(registry);

        var init = handler.Process(
            """{"id":1,"jsonrpc":"2.0","method":"ClientLibrary.initSession","params":{"sessionId":"session-b"}}""",
            null);
        var authorization = handler.Process(
            """{"id":2,"jsonrpc":"2.0","method":"ClientLibrary.queryAuthorizationCode"}""",
            init.SessionId);
        var account = handler.Process(
            """{"id":3,"jsonrpc":"2.0","method":"ClientLibrary.queryGameAccountName"}""",
            init.SessionId);

        Assert.Equal("session-b", init.SessionId);
        Assert.Contains("\"result\": \"token-b\"", authorization.Response);
        Assert.Contains("\"result\": \"Beta\"", account.Response);
    }

    [Fact]
    public void JsonRpcHandlerRoutesAuthorizationCodeFromRequestSessionIdAcrossConnections()
    {
        var registry = new GameforgeSessionRegistry();
        registry.Register(new GameforgeSessionInfo("session-a", "Alpha", "token-a"));
        var handler = new GameforgeJsonRpcHandler(registry);

        var authorization = handler.Process(
            """{"id":1,"jsonrpc":"2.0","method":"ClientLibrary.queryAuthorizationCode","params":{"sessionId":"session-a"}}""",
            null);
        var account = handler.Process(
            """{"id":2,"jsonrpc":"2.0","method":"ClientLibrary.queryGameAccountName","params":{"sessionId":"session-a"}}""",
            null);

        Assert.Equal("session-a", authorization.SessionId);
        Assert.Contains("\"result\": \"token-a\"", authorization.Response);
        Assert.Contains("\"result\": \"Alpha\"", account.Response);
    }

    [Fact]
    public void JsonRpcHandlerBindsUninitializedRequestsToNextPendingSession()
    {
        var registry = new GameforgeSessionRegistry();
        registry.Register(new GameforgeSessionInfo("session-a", "Alpha", "token-a"));
        registry.Register(new GameforgeSessionInfo("session-b", "Beta", "token-b"));
        var handler = new GameforgeJsonRpcHandler(registry);

        var first = handler.Process(
            """{"id":1,"jsonrpc":"2.0","method":"ClientLibrary.queryAuthorizationCode"}""",
            null);
        var second = handler.Process(
            """{"id":2,"jsonrpc":"2.0","method":"ClientLibrary.queryAuthorizationCode"}""",
            null);

        Assert.Equal("session-a", first.SessionId);
        Assert.Equal("session-b", second.SessionId);
        Assert.Contains("\"result\": \"token-a\"", first.Response);
        Assert.Contains("\"result\": \"token-b\"", second.Response);
    }

    [Fact]
    public void JsonRpcHandlerDoesNotReuseExplicitlyInitializedSessionForUninitializedLaunch()
    {
        var registry = new GameforgeSessionRegistry();
        registry.Register(new GameforgeSessionInfo("session-a", "Alpha", "token-a"));
        registry.Register(new GameforgeSessionInfo("session-b", "Beta", "token-b"));
        var handler = new GameforgeJsonRpcHandler(registry);

        var init = handler.Process(
            """{"id":1,"jsonrpc":"2.0","method":"ClientLibrary.initSession","params":{"sessionId":"session-a"}}""",
            null);
        var authorization = handler.Process(
            """{"id":2,"jsonrpc":"2.0","method":"ClientLibrary.queryAuthorizationCode"}""",
            null);

        Assert.Equal("session-a", init.SessionId);
        Assert.Equal("session-b", authorization.SessionId);
        Assert.Contains("\"result\": \"token-b\"", authorization.Response);
    }

    [Fact]
    public void JsonRpcHandlerRoutesUninitializedRequestByClientProcessBeforePendingQueue()
    {
        var registry = new GameforgeSessionRegistry();
        registry.Register(new GameforgeSessionInfo("session-a", "Alpha", "token-a", 100));
        registry.Register(new GameforgeSessionInfo("session-b", "Beta", "token-b", 200));
        var handler = new GameforgeJsonRpcHandler(registry);

        var existingClientRequest = handler.Process(
            """{"id":1,"jsonrpc":"2.0","method":"ClientLibrary.queryAuthorizationCode"}""",
            null,
            100);
        var newClientRequest = handler.Process(
            """{"id":2,"jsonrpc":"2.0","method":"ClientLibrary.queryAuthorizationCode"}""",
            null,
            200);

        Assert.Equal("session-a", existingClientRequest.SessionId);
        Assert.Equal("session-b", newClientRequest.SessionId);
        Assert.Contains("\"result\": \"token-a\"", existingClientRequest.Response);
        Assert.Contains("\"result\": \"token-b\"", newClientRequest.Response);
    }

    [Fact]
    public void JsonRpcHandlerFallsBackToTokenAccountNameWhenRegisteredNameIsBlank()
    {
        var registry = new GameforgeSessionRegistry();
        registry.Register(new GameforgeSessionInfo(
            "session-a",
            "",
            "header.eyJhY2NvdW50X25hbWUiOiJhZG1pbiJ9.signature"));
        var handler = new GameforgeJsonRpcHandler(registry);

        var account = handler.Process(
            """{"id":1,"jsonrpc":"2.0","method":"ClientLibrary.queryGameAccountName","params":{"sessionId":"session-a"}}""",
            null);

        Assert.Contains("\"result\": \"admin\"", account.Response);
    }
}
