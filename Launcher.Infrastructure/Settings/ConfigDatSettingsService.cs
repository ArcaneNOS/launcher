using Launcher.Application.Abstractions;
using Launcher.Domain.Settings;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Launcher.Infrastructure.Settings;

public class ConfigDatSettingsService : IConfigDatSettingsService
{
    private const string DirectXGraphicsMode = "DirectX";
    private const string DefaultScreenSize = "1024x768";
    private const string ConfigFileName = "Config.dat";
    private const string ConfigIniFileName = "Config.ini";
    private const string SoundConfigSection = "EW_Sound_Config";
    private const string SoundFxOffKey = "FxSoundOff";
    private const string SoundBgmOffKey = "BGMSoundOff";
    private const string Sound3DOffKey = "3DSoundOff";
    private const string MissingIniValue = "__missing__";
    private const int ConfigFileLength = 0x400;
    private const int FullScreenOffset = 0x00;
    private const int ScreenSizeModeOffset = 0x01;
    private const int ScreenBitDepthOffset = 0x02;
    private const int SoundFxEnabledOffset = 0x0c;
    private const int SoundBgmEnabledOffset = 0x0d;
    private const int Sound3DEnabledOffset = 0x0e;
    private const int FpsLevelOffset = 0x11;
    private static readonly int[] FpsPresets = [30, 60, 75, 90, 120, 144, 200];

    private static readonly Dictionary<int, string> ScreenSizeByCode = new()
    {
        [0] = "800x600",
        [1] = "1024x768",
        [2] = "1280x1024",
        [3] = "1280x800",
        [4] = "1440x900",
        [5] = "1024x700",
        [6] = "1680x1050"
    };

    private static readonly Dictionary<string, int> CodeByScreenSize = new(StringComparer.OrdinalIgnoreCase)
    {
        ["800x600"] = 0,
        ["1024x768"] = 1,
        ["1280x1024"] = 2,
        ["1280x800"] = 3,
        ["1440x900"] = 4,
        ["1024x700"] = 5,
        ["1680x1050"] = 6
    };

    public bool TryLoad(string installPath, LauncherSettings settings, out string errorMessage)
    {
        errorMessage = string.Empty;
        var configPath = GetConfigPath(installPath);
        if (configPath == null)
        {
            errorMessage = "Install path is not configured.";
            return false;
        }

        try
        {
            var configIniPath = GetConfigIniPath(installPath);
            if (!File.Exists(configPath) && !File.Exists(configIniPath))
            {
                errorMessage = $"Config.dat not found. Install path: {installPath}";
                return false;
            }

            if (File.Exists(configPath))
            {
                var bytes = ReadConfigBytes(configPath);
                if (bytes.Length < ConfigFileLength)
                {
                    errorMessage = $"Config.dat is invalid (expected at least {ConfigFileLength} bytes, found {bytes.Length}).";
                    return false;
                }

                DecodeIntoSettings(bytes, settings);
            }

            DecodeSoundFromConfigIni(configIniPath, settings);
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Failed to read Config.dat: {ex.Message}";
            return false;
        }
    }

    public bool TrySave(string installPath, LauncherSettings settings, out string errorMessage)
    {
        errorMessage = string.Empty;
        var configPath = GetConfigPath(installPath);
        if (configPath == null)
        {
            errorMessage = "Install path is not configured.";
            return false;
        }

        try
        {
            var bytes = File.Exists(configPath)
                ? ReadConfigBytes(configPath)
                : CreateDefaultConfig();
            if (bytes.Length < ConfigFileLength)
            {
                errorMessage = $"Config.dat is invalid (expected at least {ConfigFileLength} bytes, found {bytes.Length}).";
                return false;
            }

            EncodeFromSettings(bytes, settings);
            WriteConfigBytes(configPath, bytes);
            var configIniPath = GetConfigIniPath(installPath);
            if (File.Exists(configIniPath))
                WriteSoundConfigIni(configIniPath, settings);
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Failed to write Config.dat: {ex.Message}";
            return false;
        }
    }

    private static void DecodeIntoSettings(IReadOnlyList<byte> bytes, LauncherSettings settings)
    {
        var screenCode = bytes[ScreenSizeModeOffset];

        settings.FullScreen = bytes[FullScreenOffset] != 0;
        settings.ScreenSize = ScreenSizeByCode.TryGetValue(screenCode, out var screenSize)
            ? screenSize
            : DefaultScreenSize;

        settings.ScreenBitDepth = bytes[ScreenBitDepthOffset] == 1 ? 32 : 16;
        settings.SoundFxEnabled = bytes[SoundFxEnabledOffset] != 0;
        settings.SoundBgmEnabled = bytes[SoundBgmEnabledOffset] != 0;
        settings.Sound3DEnabled = bytes[Sound3DEnabledOffset] != 0;
        settings.GraphicsMode = DirectXGraphicsMode;

        var fpsLevel = bytes[FpsLevelOffset];
        if (fpsLevel < 1 || fpsLevel > FpsPresets.Length)
            fpsLevel = 4;

        settings.FpsLimit = FpsPresets[fpsLevel - 1];
    }

    private static void EncodeFromSettings(IList<byte> bytes, LauncherSettings settings)
    {
        var sizeCode = CodeByScreenSize.TryGetValue(settings.ScreenSize, out var code) ? code : 1;
        bytes[FullScreenOffset] = settings.FullScreen ? (byte)1 : (byte)0;
        bytes[ScreenSizeModeOffset] = (byte)sizeCode;

        bytes[ScreenBitDepthOffset] = settings.ScreenBitDepth == 32 ? (byte)1 : (byte)0;

        bytes[SoundFxEnabledOffset] = settings.SoundFxEnabled ? (byte)1 : (byte)0;
        bytes[SoundBgmEnabledOffset] = settings.SoundBgmEnabled ? (byte)1 : (byte)0;
        bytes[Sound3DEnabledOffset] = settings.Sound3DEnabled ? (byte)1 : (byte)0;

        var fpsLevel = GetClosestFpsLevel(settings.FpsLimit);
        bytes[FpsLevelOffset] = (byte)fpsLevel;
    }

    private static void DecodeSoundFromConfigIni(string configIniPath, LauncherSettings settings)
    {
        if (!File.Exists(configIniPath))
            return;

        ApplySoundOffKey(configIniPath, SoundFxOffKey, value => settings.SoundFxEnabled = value);
        ApplySoundOffKey(configIniPath, SoundBgmOffKey, value => settings.SoundBgmEnabled = value);
        ApplySoundOffKey(configIniPath, Sound3DOffKey, value => settings.Sound3DEnabled = value);
    }

    private static void ApplySoundOffKey(string configIniPath, string key, Action<bool> setEnabled)
    {
        var rawValue = ReadIniValue(SoundConfigSection, key, configIniPath);
        if (rawValue == null)
            return;

        setEnabled(!IsEnabledOff(rawValue));
    }

    private static bool IsEnabledOff(string rawValue)
    {
        return int.TryParse(rawValue.Trim(), out var value)
            ? value != 0
            : rawValue.Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    private static void WriteSoundConfigIni(string configIniPath, LauncherSettings settings)
    {
        WriteSoundOffKey(configIniPath, SoundFxOffKey, settings.SoundFxEnabled);
        WriteSoundOffKey(configIniPath, SoundBgmOffKey, settings.SoundBgmEnabled);
        WriteSoundOffKey(configIniPath, Sound3DOffKey, settings.Sound3DEnabled);
    }

    private static void WriteSoundOffKey(string configIniPath, string key, bool enabled)
    {
        if (!WritePrivateProfileString(SoundConfigSection, key, enabled ? "0" : "1", configIniPath))
            throw new IOException($"Failed to write {key} to Config.ini.");
    }

    private static string? ReadIniValue(string section, string key, string path)
    {
        var buffer = new StringBuilder(64);
        GetPrivateProfileString(section, key, MissingIniValue, buffer, buffer.Capacity, path);
        var value = buffer.ToString();
        return value.Equals(MissingIniValue, StringComparison.Ordinal) ? null : value;
    }

    private static byte[] CreateDefaultConfig()
    {
        var bytes = new byte[ConfigFileLength];

        bytes[FullScreenOffset] = 0;
        bytes[ScreenSizeModeOffset] = 1;
        bytes[ScreenBitDepthOffset] = 1;
        WriteSingle(bytes, 0x04, 1.0f);
        WriteSingle(bytes, 0x08, 0.6f);
        bytes[SoundFxEnabledOffset] = 1;
        bytes[SoundBgmEnabledOffset] = 1;
        bytes[Sound3DEnabledOffset] = 1;
        bytes[FpsLevelOffset] = 4;

        return bytes;
    }

    private static void WriteSingle(byte[] bytes, int offset, float value)
    {
        var raw = BitConverter.GetBytes(value);
        raw.CopyTo(bytes, offset);
    }

    private static int GetClosestFpsLevel(int fps)
    {
        var bestLevel = 1;
        var bestDistance = int.MaxValue;

        for (var i = 0; i < FpsPresets.Length; i++)
        {
            var distance = Math.Abs(fps - FpsPresets[i]);
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            bestLevel = i + 1;
        }

        return bestLevel;
    }

    private static byte[] ReadConfigBytes(string configPath)
    {
        return File.ReadAllBytes(configPath);
    }

    private static void WriteConfigBytes(string configPath, byte[] bytes)
    {
        if (bytes.Length == ConfigFileLength)
        {
            File.WriteAllBytes(configPath, bytes);
            return;
        }

        File.WriteAllBytes(configPath, bytes.Take(ConfigFileLength).ToArray());
    }

    private static string? GetConfigPath(string installPath)
    {
        return string.IsNullOrWhiteSpace(installPath)
            ? null
            : Path.Combine(installPath, ConfigFileName);
    }

    private static string GetConfigIniPath(string installPath)
    {
        return Path.Combine(installPath, ConfigIniFileName);
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetPrivateProfileString(
        string section,
        string key,
        string defaultValue,
        StringBuilder returnedString,
        int size,
        string fileName);

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WritePrivateProfileString(
        string section,
        string key,
        string value,
        string fileName);
}
