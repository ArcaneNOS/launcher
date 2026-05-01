using Launcher.Domain;

namespace Launcher.Tests.Domain;

public sealed class ArcaneProductTests
{
    [Fact]
    public void ProductNamesUseArcaneBrand()
    {
        Assert.Equal("Arcane", ArcaneProduct.GameName);
        Assert.Equal("Arcane launcher", ArcaneProduct.LauncherTitle);
        Assert.Equal("ArcaneLauncher", ArcaneProduct.SingleInstanceMutexName);
    }
}
