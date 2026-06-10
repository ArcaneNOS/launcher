using Launcher.Infrastructure.SystemInfo;

namespace Launcher.Tests.Infrastructure;

public sealed class HwidServiceTests
{
    [Fact]
    public void GetHwidReturnsSha256HexString()
    {
        var hwid = new HwidService().GetHwid();

        Assert.Equal(64, hwid.Length);
        Assert.True(hwid.All(Uri.IsHexDigit), "HWID must be a 64-char hex string.");
    }

    [Fact]
    public void GetHwidIsDeterministicAcrossServiceInstances()
    {
        // The id is intentionally not persisted (a stored value could be edited to spoof
        // another machine); the computation itself must therefore be deterministic.
        var first = new HwidService().GetHwid();
        var second = new HwidService().GetHwid();

        Assert.Equal(first, second);
    }

    [Fact]
    public void GetHwidIsCachedWithinAnInstance()
    {
        var service = new HwidService();

        Assert.Same(service.GetHwid(), service.GetHwid());
    }
}
