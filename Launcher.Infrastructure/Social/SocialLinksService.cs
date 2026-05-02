using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Domain.Social;

namespace Launcher.Infrastructure.Social;

public class SocialLinksService : ISocialLinksService
{
    private const string EmbeddedResourceName = "Launcher.Infrastructure.social_links.json";
    private readonly SocialLinksSettings _links;

    public SocialLinksService()
    {
        _links = LoadLinks();
    }

    public string FacebookUrl => _links.Facebook;
    public string TwitchUrl => _links.Twitch;
    public string DiscordUrl => _links.Discord;
    public string WebsiteUrl => _links.Website;

    private static SocialLinksSettings LoadLinks()
    {
        var defaults = new SocialLinksSettings();

        try
        {
            using var stream = typeof(SocialLinksService).Assembly
                .GetManifestResourceStream(EmbeddedResourceName);
            if (stream == null)
                return defaults;

            using var reader = new StreamReader(stream);
            var json = reader.ReadToEnd();
            var parsed = JsonSerializer.Deserialize<SocialLinksSettings>(json);
            if (parsed == null)
                return defaults;

            return new SocialLinksSettings
            {
                Facebook = Normalize(parsed.Facebook, defaults.Facebook),
                Twitch = Normalize(parsed.Twitch, defaults.Twitch),
                Discord = Normalize(parsed.Discord, defaults.Discord),
                Website = Normalize(parsed.Website, defaults.Website)
            };
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SocialLinksService] Failed to load social links: {ex.Message}");
            return defaults;
        }
    }

    private static string Normalize(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;

        return value.Trim();
    }
}
