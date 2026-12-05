namespace Launcher.Application.Auth;

public sealed class LinkedAccountResult
{
    public bool Success { get; init; }
    public string? Token { get; init; }
    public string? Username { get; init; }
    public string? Password { get; init; }
    public string? AccountName { get; init; }
    public long? AccountId { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }

    public static LinkedAccountResult Successful(
        string token,
        string username,
        string password,
        string accountName,
        long? accountId)
    {
        return new LinkedAccountResult
        {
            Success = true,
            Token = token,
            Username = username,
            Password = password,
            AccountName = accountName,
            AccountId = accountId
        };
    }

    public static LinkedAccountResult Failed(string code, string message)
    {
        return new LinkedAccountResult
        {
            Success = false,
            ErrorCode = code,
            ErrorMessage = message
        };
    }
}
