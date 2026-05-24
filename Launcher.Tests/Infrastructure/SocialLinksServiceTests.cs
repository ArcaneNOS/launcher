using Launcher.Infrastructure.Social;

namespace Launcher.Tests.Infrastructure;

public sealed class SocialLinksServiceTests
{
    [Fact]
    public void BundledWebsiteLinkUsesArcaneGnDomain()
    {
        var service = new SocialLinksService();

        Assert.Equal("https://arcanegn.com", service.WebsiteUrl);
    }
}
