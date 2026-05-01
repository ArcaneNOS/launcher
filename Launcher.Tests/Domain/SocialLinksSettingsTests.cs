using Launcher.Domain.Social;

namespace Launcher.Tests.Domain;

public sealed class SocialLinksSettingsTests
{
    [Fact]
    public void DefaultWebsiteUsesArcaneDomain()
    {
        var settings = new SocialLinksSettings();

        Assert.Equal("https://arcane.to/", settings.Website);
    }
}
