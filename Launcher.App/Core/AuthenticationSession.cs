namespace Launcher.App.Core;

/// <summary>
///     A consistent view of the signed-in account. Immutable so readers on any thread see
///     either the previous or the next session, never a half-updated mix of the two.
/// </summary>
public sealed record SessionSnapshot(
    string? Token,
    string? Username,
    string? AccountId,
    long? AccountNumericId)
{
    public static readonly SessionSnapshot Empty = new(null, null, null, null);

    public bool IsAuthenticated => !string.IsNullOrWhiteSpace(Token);
}

/// <summary>
///     Holds the current authentication session as an atomically swapped snapshot and raises
///     <see cref="Changed" /> on every transition. The flat properties read from the same
///     snapshot but only <see cref="Current" /> guarantees a consistent multi-field view.
/// </summary>
public sealed class AuthenticationSession
{
    private SessionSnapshot _current = SessionSnapshot.Empty;

    public event EventHandler<SessionSnapshot>? Changed;

    public SessionSnapshot Current => Volatile.Read(ref _current);

    public string? AccountId => Current.AccountId;
    public long? AccountNumericId => Current.AccountNumericId;
    public string? Token => Current.Token;
    public string? Username => Current.Username;

    public bool IsAuthenticated => Current.IsAuthenticated;

    public void Set(string? token, string? username, string? accountId = null, long? accountNumericId = null)
    {
        Publish(new SessionSnapshot(token, username, accountId, accountNumericId));
    }

    public void Clear()
    {
        Publish(SessionSnapshot.Empty);
    }

    private void Publish(SessionSnapshot snapshot)
    {
        Volatile.Write(ref _current, snapshot);
        Changed?.Invoke(this, snapshot);
    }
}
