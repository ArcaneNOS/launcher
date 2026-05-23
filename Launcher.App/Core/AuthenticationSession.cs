namespace Launcher.App.Core;

public sealed class AuthenticationSession
{
    public string? AccountId { get; private set; }
    public long? AccountNumericId { get; private set; }
    public string? Token { get; private set; }
    public string? Username { get; private set; }

    public bool IsAuthenticated => !string.IsNullOrWhiteSpace(Token);

    public void Set(string? token, string? username, string? accountId = null, long? accountNumericId = null)
    {
        Token = token;
        Username = username;
        AccountId = accountId;
        AccountNumericId = accountNumericId;
    }

    public void Clear()
    {
        Token = null;
        Username = null;
        AccountId = null;
        AccountNumericId = null;
    }
}
