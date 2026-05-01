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
                return true;
            }

            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = (payload.Length % 4) switch
            {
                2 => payload + "==",
                3 => payload + "=",
                _ => payload
            };

            var jsonBytes = Convert.FromBase64String(payload);
            var json = Encoding.UTF8.GetString(jsonBytes);
            var claims = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
            if (claims == null || !claims.TryGetValue("exp", out var expElement))
            {
                return true;
            }

            var expirationTime = DateTimeOffset.FromUnixTimeSeconds(expElement.GetInt64());
            return now.AddSeconds(30) >= expirationTime;
        }
        catch
        {
            return true;
        }
    }
}
