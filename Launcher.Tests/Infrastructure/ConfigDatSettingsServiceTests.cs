using Launcher.Domain.Settings;
using Launcher.Infrastructure.Settings;

namespace Launcher.Tests.Infrastructure;

public sealed class ConfigDatSettingsServiceTests : IDisposable
{
    private readonly string _installPath = Path.Combine(Path.GetTempPath(), "ArcaneConfigDatTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void TrySaveAndTryLoadRoundTripsLauncherSettings()
    {
        Directory.CreateDirectory(_installPath);
        var service = new ConfigDatSettingsService();
        var settings = new LauncherSettings
        {
            FullScreen = true,
            GraphicsMode = "OpenGL",
            ScreenSize = "1280x1024",
            ScreenBitDepth = 16,
            SoundFxEnabled = false,
            SoundBgmEnabled = true,
            Sound3DEnabled = false,
            FpsLimit = 120,
            GameLanguage = 2
        };

        Assert.True(service.TrySave(_installPath, settings, out var saveError), saveError);

        var loaded = new LauncherSettings();
        Assert.True(service.TryLoad(_installPath, loaded, out var loadError), loadError);
        Assert.True(loaded.FullScreen);
        Assert.Equal("OpenGL", loaded.GraphicsMode);
        Assert.Equal("1280x1024", loaded.ScreenSize);
        Assert.Equal(16, loaded.ScreenBitDepth);
        Assert.False(loaded.SoundFxEnabled);
        Assert.True(loaded.SoundBgmEnabled);
        Assert.False(loaded.Sound3DEnabled);
        Assert.Equal(120, loaded.FpsLimit);
        Assert.Equal(2, loaded.GameLanguage);
    }

    public void Dispose()
    {
        if (Directory.Exists(_installPath))
        {
            Directory.Delete(_installPath, true);
        }
    }
}
