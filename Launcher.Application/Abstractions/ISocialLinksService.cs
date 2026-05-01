namespace Launcher.Application.Abstractions;

public interface ISocialLinksService
{
    string FacebookUrl { get; }
    string TwitchUrl { get; }
    string DiscordUrl { get; }
    string WebsiteUrl { get; }
}
