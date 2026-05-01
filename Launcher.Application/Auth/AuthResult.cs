namespace Launcher.Application.Auth;

public sealed class AuthResult
{
    public bool Success { get; init; }
    public string? Token { get; init; }
    public string? AccountName { get; init; }
    public long? AccountId { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }

    public static AuthResult Successful(string token, string accountName, long? accountId)
    {
        return new AuthResult
        {
            Success = true,
            Token = token,
            AccountName = accountName,
            AccountId = accountId
        };
    }

    public static AuthResult Failed(string code, string message)
    {
        return new AuthResult
        {
            Success = false,
            ErrorCode = code,
            ErrorMessage = message
        };
    }
}
