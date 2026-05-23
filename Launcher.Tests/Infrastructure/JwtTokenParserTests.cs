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
    public void IsExpiredReturnsFalseForOpaqueToken()
    {
        Assert.False(JwtTokenParser.IsExpired("not-a-jwt", Now));
    }

    [Fact]
    public void ShouldRefreshReturnsTrueForJwtWithoutExpiration()
    {
        var token = $"header.{Base64Url(JsonSerializer.Serialize(new { account_name = "admin" }))}.signature";

        Assert.True(JwtTokenParser.ShouldRefresh(token, Now));
    }

    [Fact]
    public void ShouldRefreshReturnsFalseForOpaqueToken()
    {
        Assert.False(JwtTokenParser.ShouldRefresh("not-a-jwt", Now));
    }

    [Fact]
    public void TryGetStringClaimReturnsClaimValue()
    {
        var token = CreateToken(Now.AddMinutes(5), "admin");

        var found = JwtTokenParser.TryGetStringClaim(token, "account_name", out var value);

        Assert.True(found);
        Assert.Equal("admin", value);
    }

    [Fact]
    public void IsExpiredReturnsTrueForBlankToken()
    {
        Assert.True(JwtTokenParser.IsExpired(" ", Now));
    }

    private static string CreateToken(DateTimeOffset expiration, string? accountName = null)
    {
        var payload = accountName is null
            ? JsonSerializer.Serialize(new { exp = expiration.ToUnixTimeSeconds() })
            : JsonSerializer.Serialize(new { exp = expiration.ToUnixTimeSeconds(), account_name = accountName });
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
