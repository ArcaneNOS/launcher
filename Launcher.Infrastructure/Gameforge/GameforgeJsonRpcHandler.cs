using System.Text.Json;
using Launcher.Infrastructure.Auth;

namespace Launcher.Infrastructure.Gameforge;

public sealed record GameforgeJsonRpcProcessResult(string Response, string? SessionId);

public sealed class GameforgeJsonRpcHandler
{
    private readonly GameforgeSessionRegistry _registry;

    public GameforgeJsonRpcHandler(GameforgeSessionRegistry registry)
    {
        _registry = registry;
    }

    public GameforgeJsonRpcProcessResult Process(
        string request,
        string? activeSessionId,
        int? clientProcessId = null)
    {
        using var doc = JsonDocument.Parse(request);
        var root = doc.RootElement;
        var id = root.GetProperty("id");
        var jsonrpc = root.GetProperty("jsonrpc").GetString() ?? "2.0";
        var method = root.GetProperty("method").GetString() ?? string.Empty;
        var sessionId = ResolveRequestSessionId(root) ?? activeSessionId;

        var result = method switch
        {
            "ClientLibrary.isClientRunning" => "true",
            "ClientLibrary.initSession" => ResolveInitSession(root, clientProcessId, ref sessionId),
            "ClientLibrary.queryAuthorizationCode" => ResolveSessionValue(ref sessionId, clientProcessId, session => session.Token),
            "ClientLibrary.queryGameAccountName" => ResolveSessionValue(ref sessionId, clientProcessId, ResolveAccountName),
            _ => null
        };

        return string.IsNullOrEmpty(result)
            ? new GameforgeJsonRpcProcessResult(string.Empty, sessionId)
            : new GameforgeJsonRpcProcessResult(FormatResponse(id, jsonrpc, result), sessionId);
    }

    private string ResolveInitSession(JsonElement root, int? clientProcessId, ref string? activeSessionId)
    {
        activeSessionId = ResolveRequestSessionId(root) ?? activeSessionId;
        if (!string.IsNullOrWhiteSpace(activeSessionId))
        {
            _registry.TryClaim(activeSessionId, out _);
            return activeSessionId;
        }

        if (_registry.TryClaimByClientProcessId(clientProcessId, out var processSession))
        {
            activeSessionId = processSession.SessionId;
            return processSession.SessionId;
        }

        if (_registry.TryClaimNextPending(out var session))
        {
            activeSessionId = session.SessionId;
            return session.SessionId;
        }

        return string.Empty;
    }

    private static string? ResolveRequestSessionId(JsonElement root)
    {
        if (root.TryGetProperty("params", out var parameters) &&
            parameters.TryGetProperty("sessionId", out var session) &&
            !string.IsNullOrWhiteSpace(session.GetString()))
        {
            return session.GetString();
        }

        return null;
    }

    private string? ResolveSessionValue(
        ref string? sessionId,
        int? clientProcessId,
        Func<GameforgeSessionInfo, string> selector)
    {
        if (_registry.TryClaim(sessionId, out var session))
        {
            sessionId = session.SessionId;
            return selector(session);
        }

        if (_registry.TryClaimByClientProcessId(clientProcessId, out session))
        {
            sessionId = session.SessionId;
            return selector(session);
        }

        if (_registry.TryClaimNextPending(out session))
        {
            sessionId = session.SessionId;
            return selector(session);
        }

        return null;
    }

    private static string ResolveAccountName(GameforgeSessionInfo session)
    {
        if (!string.IsNullOrWhiteSpace(session.AccountName))
            return session.AccountName;

        return JwtTokenParser.TryGetStringClaim(session.Token, "account_name", out var accountName)
            ? accountName
            : string.Empty;
    }

    private static string FormatResponse(JsonElement id, string jsonrpc, string result)
    {
        var idValue = id.ValueKind == JsonValueKind.Number
            ? id.GetInt32().ToString()
            : $"\"{id.GetString()}\"";

        return $"{{\n    \"id\": {idValue},\n    \"jsonrpc\": \"{jsonrpc}\",\n    \"result\": \"{result}\"\n}}";
    }
}
