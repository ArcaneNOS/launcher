using System.Text.Json.Serialization;

namespace Launcher.Domain.Social;

public sealed class SocialLinksSettings
{
    [JsonPropertyName("facebook")] public string Facebook { get; set; } = "https://www.facebook.com/";
    [JsonPropertyName("twitch")] public string Twitch { get; set; } = "https://www.twitch.tv/";
    [JsonPropertyName("discord")] public string Discord { get; set; } = "https://discord.com/";
    [JsonPropertyName("website")] public string Website { get; set; } = "https://arcanegn.com";
}
