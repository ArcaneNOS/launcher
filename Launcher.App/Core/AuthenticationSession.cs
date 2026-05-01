namespace Launcher.App.Core;

public sealed class AuthenticationSession
{
    public string? Token { get; private set; }
    public string? Username { get; private set; }

    public bool IsAuthenticated => !string.IsNullOrWhiteSpace(Token);

    public void Set(string? token, string? username)
    {
        Token = token;
        Username = username;
    }

    public void Clear()
    {
        Token = null;
        Username = null;
    }
}