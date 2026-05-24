namespace Launcher.Infrastructure.Game;

public enum GameLaunchSessionError
{
    None,
    InstanceLimitReached,
    AccountAlreadyRunning
}

public sealed class GameLaunchSessionTracker
{
    private readonly List<GameLaunchSession> _sessions = new();
    private readonly object _syncRoot = new();

    public GameLaunchSessionTracker(int maxRunningInstances)
    {
        MaxRunningInstances = Math.Max(1, maxRunningInstances);
    }

    public int MaxRunningInstances { get; }

    public int RunningCount
    {
        get
        {
            lock (_syncRoot)
            {
                return _sessions.Count;
            }
        }
    }

    public bool TryRegister(
        string? accountId,
        string? accountName,
        string pipeName,
        out GameLaunchSessionError error)
    {
        lock (_syncRoot)
        {
            if (_sessions.Count >= MaxRunningInstances)
            {
                error = GameLaunchSessionError.InstanceLimitReached;
                return false;
            }

            if (!string.IsNullOrWhiteSpace(accountId) &&
                _sessions.Any(session => session.AccountId == accountId))
            {
                error = GameLaunchSessionError.AccountAlreadyRunning;
                return false;
            }

            _sessions.Add(new GameLaunchSession(accountId, accountName, pipeName));
            error = GameLaunchSessionError.None;
            return true;
        }
    }

    public bool IsAccountRunning(string? accountId)
    {
        if (string.IsNullOrWhiteSpace(accountId))
            return false;

        lock (_syncRoot)
        {
            return _sessions.Any(session => session.AccountId == accountId);
        }
    }

    public bool IsPipeRunning(string pipeName)
    {
        lock (_syncRoot)
        {
            return _sessions.Any(session => session.PipeName == pipeName);
        }
    }

    public bool RemovePipe(string pipeName)
    {
        lock (_syncRoot)
        {
            return _sessions.RemoveAll(session => session.PipeName == pipeName) > 0;
        }
    }

    public void RemoveAccount(string? accountId)
    {
        lock (_syncRoot)
        {
            _sessions.RemoveAll(session => session.AccountId == accountId);
        }
    }

    private sealed class GameLaunchSession
    {
        public GameLaunchSession(string? accountId, string? accountName, string pipeName)
        {
            AccountId = accountId;
            AccountName = accountName;
            PipeName = pipeName;
        }

        public string? AccountId { get; }
        public string? AccountName { get; }
        public string PipeName { get; }
    }
}
