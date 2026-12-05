using System.Text.Json.Serialization;

namespace Launcher.Domain.Social;

public sealed class SocialLinksSettings
{
    [JsonPropertyName("discord")] public string Discord { get; set; } = "https://discord.gg/QCv5nhAN2k";
    [JsonPropertyName("website")] public string Website { get; set; } = "https://arcanegn.com";
}
