using Launcher.Infrastructure.Social;

namespace Launcher.Tests.Social;

public sealed class SocialLinksServiceTests
{
    [Fact]
    public void BundledWebsiteLinkUsesArcaneGnDomain()
    {
        var service = new SocialLinksService();

        Assert.Equal("https://arcanegn.com", service.WebsiteUrl);
    }

    [Fact]
    public void BundledDiscordLinkUsesArcaneInvite()
    {
        var service = new SocialLinksService();

        Assert.Equal("https://discord.gg/QCv5nhAN2k", service.DiscordUrl);
    }
}
