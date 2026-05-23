using Launcher.Application.Abstractions;

namespace Launcher.Infrastructure.Auth;

public sealed class JwtAuthTokenValidator : IAuthTokenValidator
{
    public bool IsExpired(string? token)
    {
        return JwtTokenParser.IsExpired(token, DateTimeOffset.UtcNow);
    }

    public bool ShouldRefresh(string? token)
    {
        return JwtTokenParser.ShouldRefresh(token, DateTimeOffset.UtcNow);
    }
}
