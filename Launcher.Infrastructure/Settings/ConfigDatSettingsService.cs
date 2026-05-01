using Launcher.Application.Abstractions;
using Launcher.Domain.Settings;
using System.IO;

namespace Launcher.Infrastructure.Settings;

public class ConfigDatSettingsService : IConfigDatSettingsService
{
    private const string DirectXGraphicsMode = "DirectX";
    private const string OpenGlGraphicsMode = "OpenGL";
    private const string DefaultScreenSize = "1024x768";
    private const string ConfigFileName = "Config.dat";
    private const int MinChunksRequired = 9;
    private const int ConfigChunkCount = 10;
    private static readonly int[] FpsPresets = [30, 60, 75, 90, 120, 144, 200];

    private static readonly Dictionary<int, string> ScreenSizeByCode = new()
    {
        [1] = "1024x768",
        [2] = "1280x1024",
        [3] = "1280x800",
        [4] = "1440x900",
        [5] = "1024x700",
        [6] = "1680x1050"
    };

    private static readonly Dictionary<string, int> CodeByScreenSize = new(StringComparer.OrdinalIgnoreCase)
    {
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
            if (!File.Exists(configPath))
            {
                errorMessage = $"Config.dat not found. Install path: {installPath}";
                return false;
            }

            var chunks = ReadChunks(configPath);
            if (chunks.Count < MinChunksRequired)
            {
                errorMessage = "Config.dat is invalid (too short).";
                return false;
            }

            DecodeIntoSettings(chunks, settings);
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
            var chunks = File.Exists(configPath)
                ? ReadChunks(configPath)
                : CreateDefaultChunks();
            if (chunks.Count < MinChunksRequired)
            {
                errorMessage = "Config.dat is invalid (too short).";
                return false;
            }

            EncodeFromSettings(chunks, settings);
            WriteChunks(configPath, chunks);
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Failed to write Config.dat: {ex.Message}";
            return false;
        }
    }

    private static void DecodeIntoSettings(IReadOnlyList<string> chunks, LauncherSettings settings)
    {
        var resolutionChunk = NormalizeChunk(chunks[0]);
        var screenCode = ParseLowByte(resolutionChunk);
        if (screenCode == 0)
            screenCode = 1;

        settings.FullScreen = resolutionChunk.StartsWith("01", StringComparison.OrdinalIgnoreCase);
        settings.ScreenSize = ScreenSizeByCode.TryGetValue(screenCode, out var screenSize)
            ? screenSize
            : DefaultScreenSize;

        settings.ScreenBitDepth = NormalizeChunk(chunks[1]).StartsWith("01", StringComparison.OrdinalIgnoreCase) ? 32 : 16;

        var soundChunk = NormalizeChunk(chunks[6]);
        settings.SoundFxEnabled = soundChunk is "0100" or "0101";
        settings.SoundBgmEnabled = soundChunk is "0001" or "0101";
        settings.Sound3DEnabled = NormalizeChunk(chunks[7]) == "0100";

        var graphicsChunk = NormalizeChunk(chunks[8]);
        settings.GraphicsMode = graphicsChunk.StartsWith("01", StringComparison.OrdinalIgnoreCase)
            ? OpenGlGraphicsMode
            : DirectXGraphicsMode;

        var fpsLevel = ParseLowByte(graphicsChunk);
        if (fpsLevel < 1 || fpsLevel > FpsPresets.Length)
            fpsLevel = 4;

        settings.FpsLimit = FpsPresets[fpsLevel - 1];

        if (chunks.Count > 9)
        {
            settings.GameLanguage = Math.Clamp(ParseLowByte(NormalizeChunk(chunks[9])), 0, 7);
        }
    }

    private static void EncodeFromSettings(IList<string> chunks, LauncherSettings settings)
    {
        var sizeCode = CodeByScreenSize.TryGetValue(settings.ScreenSize, out var code) ? code : 1;
        chunks[0] = $"{(settings.FullScreen ? "01" : "00")}{sizeCode:X2}".ToLowerInvariant();

        chunks[1] = settings.ScreenBitDepth == 32 ? "0100" : "0000";

        chunks[6] = (settings.SoundFxEnabled, settings.SoundBgmEnabled) switch
        {
            (true, true) => "0101",
            (true, false) => "0100",
            (false, true) => "0001",
            _ => "0000"
        };

        chunks[7] = settings.Sound3DEnabled ? "0100" : "0000";

        var fpsLevel = GetClosestFpsLevel(settings.FpsLimit);
        var modePrefix = settings.GraphicsMode.Equals(
            OpenGlGraphicsMode,
            StringComparison.OrdinalIgnoreCase)
            ? "01"
            : "00";

        chunks[8] = $"{modePrefix}{fpsLevel:X2}".ToLowerInvariant();

        EnsureChunkCount(chunks, ConfigChunkCount);
        chunks[9] = $"00{Math.Clamp(settings.GameLanguage, 0, 7):X2}".ToLowerInvariant();
    }

    private static List<string> CreateDefaultChunks()
    {
        return Enumerable.Repeat("0000", ConfigChunkCount).ToList();
    }

    private static void EnsureChunkCount(IList<string> chunks, int count)
    {
        while (chunks.Count < count)
        {
            chunks.Add("0000");
        }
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

    private static int ParseLowByte(string fourHexChars)
    {
        if (fourHexChars.Length != 4)
            return 0;

        return int.TryParse(fourHexChars[2..], System.Globalization.NumberStyles.HexNumber, null, out var value)
            ? value
            : 0;
    }

    private static string NormalizeChunk(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "0000";

        var chunk = raw.Trim().ToLowerInvariant();
        return chunk.Length == 4 ? chunk : "0000";
    }

    private static List<string> ReadChunks(string configPath)
    {
        var bytes = File.ReadAllBytes(configPath);
        var chunks = new List<string>(bytes.Length / 2);

        for (var i = 0; i + 1 < bytes.Length; i += 2)
        {
            chunks.Add($"{bytes[i]:x2}{bytes[i + 1]:x2}");
        }

        return chunks;
    }

    private static void WriteChunks(string configPath, IEnumerable<string> chunks)
    {
        var hex = string.Concat(chunks.Select(NormalizeChunk));
        var bytes = Convert.FromHexString(hex);
        File.WriteAllBytes(configPath, bytes);
    }

    private static string? GetConfigPath(string installPath)
    {
        return string.IsNullOrWhiteSpace(installPath)
            ? null
            : Path.Combine(installPath, ConfigFileName);
    }
}
