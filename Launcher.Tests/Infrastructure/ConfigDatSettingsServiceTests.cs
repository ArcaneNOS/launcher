using Launcher.Domain.Settings;
using Launcher.Infrastructure.Settings;

namespace Launcher.Tests.Infrastructure;

public sealed class ConfigDatSettingsServiceTests : IDisposable
{
    private readonly string _installPath = Path.Combine(Path.GetTempPath(), "ArcaneConfigDatTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void TryLoadReadsClientBinaryConfigWithoutOverwritingLaunchLanguage()
    {
        Directory.CreateDirectory(_installPath);
        var configPath = Path.Combine(_installPath, "Config.dat");
        var bytes = CreateConfigBlock();
        bytes[0x00] = 1;
        bytes[0x01] = 3;
        bytes[0x02] = 1;
        bytes[0x0c] = 1;
        bytes[0x0d] = 0;
        bytes[0x0e] = 1;
        bytes[0x11] = 5;
        bytes[0x13] = 2;
        bytes[0xc4] = 7;
        File.WriteAllBytes(configPath, bytes);

        var service = new ConfigDatSettingsService();
        var settings = new LauncherSettings
        {
            GameLanguage = 6
        };

        Assert.True(service.TryLoad(_installPath, settings, out var loadError), loadError);

        Assert.True(settings.FullScreen);
        Assert.Equal("DirectX", settings.GraphicsMode);
        Assert.Equal("1280x800", settings.ScreenSize);
        Assert.Equal(32, settings.ScreenBitDepth);
        Assert.True(settings.SoundFxEnabled);
        Assert.False(settings.SoundBgmEnabled);
        Assert.True(settings.Sound3DEnabled);
        Assert.Equal(120, settings.FpsLimit);
        Assert.Equal(6, settings.GameLanguage);
    }

    [Fact]
    public void TrySaveUpdatesClientBinaryConfigOffsetsAndPreservesUnknownBytes()
    {
        Directory.CreateDirectory(_installPath);
        var configPath = Path.Combine(_installPath, "Config.dat");
        var bytes = CreateConfigBlock(0xaa);
        bytes[0x03] = 0x77;
        bytes[0x0f] = 0x88;
        bytes[0x10] = 0x99;
        bytes[0x13] = 0x66;
        bytes[0xc4] = 0x55;
        bytes[^1] = 0xcc;
        File.WriteAllBytes(configPath, bytes);

        var service = new ConfigDatSettingsService();
        var settings = new LauncherSettings
        {
            FullScreen = true,
            GraphicsMode = "OpenGL",
            ScreenSize = "1440x900",
            ScreenBitDepth = 32,
            SoundFxEnabled = false,
            SoundBgmEnabled = true,
            Sound3DEnabled = false,
            FpsLimit = 144,
            GameLanguage = 7
        };

        Assert.True(service.TrySave(_installPath, settings, out var saveError), saveError);

        var saved = File.ReadAllBytes(configPath);
        Assert.Equal(1024, saved.Length);
        Assert.Equal(1, saved[0x00]);
        Assert.Equal(4, saved[0x01]);
        Assert.Equal(1, saved[0x02]);
        Assert.Equal(0, saved[0x0c]);
        Assert.Equal(1, saved[0x0d]);
        Assert.Equal(0, saved[0x0e]);
        Assert.Equal(6, saved[0x11]);
        Assert.Equal(0x77, saved[0x03]);
        Assert.Equal(0x88, saved[0x0f]);
        Assert.Equal(0x99, saved[0x10]);
        Assert.Equal(0x66, saved[0x13]);
        Assert.Equal(0x55, saved[0xc4]);
        Assert.Equal(0xcc, saved[^1]);
    }

    [Fact]
    public void TryLoadUsesConfigIniSoundOffKeysWhenPresent()
    {
        Directory.CreateDirectory(_installPath);
        var configPath = Path.Combine(_installPath, "Config.dat");
        var bytes = CreateConfigBlock();
        bytes[0x0c] = 0;
        bytes[0x0d] = 0;
        bytes[0x0e] = 0;
        File.WriteAllBytes(configPath, bytes);
        File.WriteAllText(
            Path.Combine(_installPath, "Config.ini"),
            """
            [EW_Sound_Config]
            FxSoundOff=0
            BGMSoundOff=1
            3DSoundOff=0
            """);

        var service = new ConfigDatSettingsService();
        var settings = new LauncherSettings();

        Assert.True(service.TryLoad(_installPath, settings, out var loadError), loadError);

        Assert.True(settings.SoundFxEnabled);
        Assert.False(settings.SoundBgmEnabled);
        Assert.True(settings.Sound3DEnabled);
    }

    [Fact]
    public void TrySaveUpdatesConfigIniSoundOffKeys()
    {
        Directory.CreateDirectory(_installPath);
        var configPath = Path.Combine(_installPath, "Config.dat");
        File.WriteAllBytes(configPath, CreateConfigBlock());
        var iniPath = Path.Combine(_installPath, "Config.ini");
        File.WriteAllText(
            iniPath,
            """
            [EW_Sound_Config]
            FxSoundOff=0
            BGMSoundOff=0
            3DSoundOff=0
            """);

        var service = new ConfigDatSettingsService();
        var settings = new LauncherSettings
        {
            SoundFxEnabled = false,
            SoundBgmEnabled = true,
            Sound3DEnabled = false
        };

        Assert.True(service.TrySave(_installPath, settings, out var saveError), saveError);

        var savedIni = File.ReadAllText(iniPath);
        Assert.Contains("FxSoundOff=1", savedIni);
        Assert.Contains("BGMSoundOff=0", savedIni);
        Assert.Contains("3DSoundOff=1", savedIni);
    }

    [Fact]
    public void TrySaveDoesNotCreateConfigIniWhenItIsMissing()
    {
        Directory.CreateDirectory(_installPath);
        File.WriteAllBytes(Path.Combine(_installPath, "Config.dat"), CreateConfigBlock());

        var service = new ConfigDatSettingsService();

        Assert.True(service.TrySave(_installPath, new LauncherSettings(), out var saveError), saveError);

        Assert.False(File.Exists(Path.Combine(_installPath, "Config.ini")));
    }

    [Fact]
    public void TrySaveCreatesClientSizedBinaryConfigWhenFileIsMissing()
    {
        Directory.CreateDirectory(_installPath);
        var service = new ConfigDatSettingsService();

        Assert.True(service.TrySave(_installPath, new LauncherSettings(), out var saveError), saveError);

        var saved = File.ReadAllBytes(Path.Combine(_installPath, "Config.dat"));
        Assert.Equal(1024, saved.Length);
    }

    public void Dispose()
    {
        if (Directory.Exists(_installPath))
        {
            Directory.Delete(_installPath, true);
        }
    }

    private static byte[] CreateConfigBlock(byte fill = 0)
    {
        var bytes = new byte[1024];
        if (fill != 0)
            Array.Fill(bytes, fill);

        return bytes;
    }
}
