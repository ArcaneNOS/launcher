using System.Collections.Concurrent;

namespace Launcher.Infrastructure.Gameforge;

public sealed record GameforgeSessionInfo(
    string SessionId,
    string AccountName,
    string Token,
    int? ProcessId = null);

public sealed class GameforgeSessionRegistry
{
    private readonly ConcurrentDictionary<string, GameforgeSessionInfo> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _claimedSessionIds = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _pendingSessionIds = new();

    public void Register(GameforgeSessionInfo session)
    {
        _sessions[session.SessionId] = session;
        _pendingSessionIds.Enqueue(session.SessionId);
    }

    public void Unregister(string sessionId)
    {
        _sessions.TryRemove(sessionId, out _);
        _claimedSessionIds.TryRemove(sessionId, out _);
    }

    public void AttachProcess(string sessionId, int processId)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || processId <= 0)
            return;

        if (_sessions.TryGetValue(sessionId, out var existing))
            _sessions[sessionId] = existing with { ProcessId = processId };
    }

    public bool TryGet(string? sessionId, out GameforgeSessionInfo session)
    {
        if (!string.IsNullOrWhiteSpace(sessionId) && _sessions.TryGetValue(sessionId, out session!))
            return true;

        session = null!;
        return false;
    }

    public bool TryClaim(string? sessionId, out GameforgeSessionInfo session)
    {
        if (!TryGet(sessionId, out session))
            return false;

        _claimedSessionIds[session.SessionId] = 0;
        return true;
    }

    public bool TryClaimByClientProcessId(int? processId, out GameforgeSessionInfo session)
    {
        if (!processId.HasValue || processId.Value <= 0)
        {
            session = null!;
            return false;
        }

        foreach (var candidate in _sessions.Values)
        {
            if (candidate.ProcessId != processId.Value)
                continue;

            _claimedSessionIds[candidate.SessionId] = 0;
            session = candidate;
            return true;
        }

        session = null!;
        return false;
    }

    public bool TryClaimNextPending(out GameforgeSessionInfo session)
    {
        while (_pendingSessionIds.TryDequeue(out var sessionId))
        {
            if (_claimedSessionIds.ContainsKey(sessionId))
                continue;

            if (TryClaim(sessionId, out session))
                return true;
        }

        session = null!;
        return false;
    }
}
