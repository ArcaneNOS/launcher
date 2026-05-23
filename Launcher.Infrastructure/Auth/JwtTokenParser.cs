using System.Text;
using System.Text.Json;

namespace Launcher.Infrastructure.Auth;

public static class JwtTokenParser
{
    public static bool IsExpired(string? token, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return true;
        }

        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3)
            {
                return false;
            }

            var claims = ReadJwtClaims(parts[1]);
            if (claims == null || !claims.TryGetValue("exp", out var expElement))
            {
                return false;
            }

            var expirationTime = DateTimeOffset.FromUnixTimeSeconds(expElement.GetInt64());
            return now.AddSeconds(30) >= expirationTime;
        }
        catch
        {
            return false;
        }
    }

    public static bool ShouldRefresh(string? token, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(token))
            return true;

        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3)
                return false;

            var claims = ReadJwtClaims(parts[1]);
            if (claims == null)
                return false;

            if (!claims.TryGetValue("exp", out var expElement))
                return true;

            var expirationTime = DateTimeOffset.FromUnixTimeSeconds(expElement.GetInt64());
            return now.AddSeconds(30) >= expirationTime;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryGetStringClaim(string? token, string claimName, out string value)
    {
        value = string.Empty;
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(claimName))
            return false;

        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3)
                return false;

            var claims = ReadJwtClaims(parts[1]);
            if (claims == null ||
                !claims.TryGetValue(claimName, out var claim) ||
                claim.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            value = claim.GetString() ?? string.Empty;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            value = string.Empty;
            return false;
        }
    }

    private static Dictionary<string, JsonElement>? ReadJwtClaims(string payload)
    {
        payload = payload.Replace('-', '+').Replace('_', '/');
        payload = (payload.Length % 4) switch
        {
            2 => payload + "==",
            3 => payload + "=",
            _ => payload
        };

        var jsonBytes = Convert.FromBase64String(payload);
        var json = Encoding.UTF8.GetString(jsonBytes);
        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
    }
}
