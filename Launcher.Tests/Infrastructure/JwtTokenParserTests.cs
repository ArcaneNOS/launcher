using System.Text;
using System.Text.Json;
using Launcher.Infrastructure.Auth;

namespace Launcher.Tests.Infrastructure;

public sealed class JwtTokenParserTests
{
    private static readonly DateTimeOffset Now = new(2026, 05, 01, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void IsExpiredReturnsFalseWhenTokenExpiresAfterBuffer()
    {
        var token = CreateToken(Now.AddMinutes(5));

        Assert.False(JwtTokenParser.IsExpired(token, Now));
    }

    [Fact]
    public void IsExpiredReturnsTrueWhenTokenExpiresWithinThirtySeconds()
    {
        var token = CreateToken(Now.AddSeconds(20));

        Assert.True(JwtTokenParser.IsExpired(token, Now));
    }

    [Fact]
    public void IsExpiredReturnsTrueForInvalidToken()
    {
        Assert.True(JwtTokenParser.IsExpired("not-a-jwt", Now));
    }

    private static string CreateToken(DateTimeOffset expiration)
    {
        var payload = JsonSerializer.Serialize(new { exp = expiration.ToUnixTimeSeconds() });
        return $"header.{Base64Url(payload)}.signature";
    }

    private static string Base64Url(string value)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(value))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }
}
