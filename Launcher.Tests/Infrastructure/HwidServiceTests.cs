using Launcher.Infrastructure.SystemInfo;

namespace Launcher.Tests.Infrastructure;

public sealed class HwidServiceTests : IDisposable
{
    private readonly string _tempDirectory = Path.Combine(
        Path.GetTempPath(),
        "ArcaneHwidServiceTests",
        Guid.NewGuid().ToString("N"));

    private string PersistencePath => Path.Combine(_tempDirectory, "hwid.dat");

    [Fact]
    public void GetHwidReturnsStableValueAcrossServiceInstances()
    {
        var first = new HwidService(persistencePath: PersistencePath).GetHwid();
        var second = new HwidService(persistencePath: PersistencePath).GetHwid();

        Assert.Equal(first, second);
        Assert.Equal(64, first.Length);
        Assert.True(first.All(Uri.IsHexDigit), "HWID must be a 64-char hex string.");
        Assert.True(File.Exists(PersistencePath), "HWID must be persisted so it cannot drift between runs.");
    }

    [Fact]
    public void GetHwidPrefersPersistedValueOverComputedOne()
    {
        Directory.CreateDirectory(_tempDirectory);
        var pinned = new string('a', 64);
        File.WriteAllText(PersistencePath, pinned);

        var hwid = new HwidService(persistencePath: PersistencePath).GetHwid();

        Assert.Equal(pinned, hwid);
    }

    [Fact]
    public void GetHwidRecomputesWhenPersistedValueIsInvalid()
    {
        Directory.CreateDirectory(_tempDirectory);
        File.WriteAllText(PersistencePath, "not-a-valid-hwid");

        var hwid = new HwidService(persistencePath: PersistencePath).GetHwid();

        Assert.Equal(64, hwid.Length);
        Assert.True(hwid.All(Uri.IsHexDigit));
        Assert.Equal(hwid, File.ReadAllText(PersistencePath).Trim());
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, true);
    }
}
