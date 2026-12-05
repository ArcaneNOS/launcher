using System.Text.Json;
using System.Text.Json.Serialization;

namespace Launcher.Infrastructure.Settings;

public sealed record LauncherEndpoints(Uri ApiBase, Uri? NewsManifest)
{
    public const string EnvironmentVariable = "ARCANE_API_BASE_URL";
    public const string ConfigurationFile = "launcher.config.json";

    public static LauncherEndpoints Load(string directory, string? environmentUrl)
    {
        var value = environmentUrl;
        if (string.IsNullOrWhiteSpace(value))
        {
            var path = Path.Combine(directory, ConfigurationFile);
            if (File.Exists(path))
            {
                try
                {
                    using var file = File.OpenRead(path);
                    value = JsonSerializer.Deserialize<Configuration>(file)?.ApiBaseUrl;
                }
                catch (JsonException ex)
                {
                    throw new InvalidDataException($"Invalid JSON in {ConfigurationFile}.", ex);
                }
            }
        }

#if LOCALHOST
        if (string.IsNullOrWhiteSpace(value))
            value = "http://127.0.0.1:6000";
        Uri? newsManifest = null;
#else
        var newsManifest = new Uri("https://cdn.arcanegn.com/launcher/news/news.v1.json");
#endif
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) ||
            string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            throw new InvalidDataException(
                $"Set {EnvironmentVariable} or apiBaseUrl in {ConfigurationFile} beside the launcher " +
                "to the backend HTTPS base URL. Local development may use HTTP on loopback.");
        }

        return new LauncherEndpoints(new Uri(uri.AbsoluteUri.TrimEnd('/') + "/"), newsManifest);
    }

    private sealed record Configuration([property: JsonPropertyName("apiBaseUrl")] string? ApiBaseUrl);
}
