namespace Launcher.Services.Interfaces;

public interface ISocialLinksService
{
    string FacebookUrl { get; }
    string TwitchUrl { get; }
    string DiscordUrl { get; }
    string WebsiteUrl { get; }
}
