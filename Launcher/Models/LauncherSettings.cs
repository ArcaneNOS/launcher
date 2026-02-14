using System.Text.Json.Serialization;

namespace Launcher.Models;

public class LauncherSettings
{
    [JsonPropertyName("installPath")] public string InstallPath { get; set; } = string.Empty;

    [JsonPropertyName("theme")] public LauncherTheme Theme { get; set; } = LauncherTheme.Dark;

    [JsonPropertyName("language")] public string Language { get; set; } = string.Empty; // Empty = use system language

    [JsonPropertyName("autoUpdate")] public bool AutoUpdate { get; set; } = true;

    [JsonPropertyName("minimizeToTray")] public bool MinimizeToTray { get; set; } = true;

    [JsonPropertyName("maxDownloadSpeed")]
    public long MaxDownloadSpeedBytesPerSecond { get; set; } = 0; // 0 = unlimited

    [JsonPropertyName("parallelDownloads")]
    public int ParallelDownloads { get; set; } = 4;

    // Cached game state for instant startup display
    [JsonPropertyName("cachedGameState")] public GameState CachedGameState { get; set; } = GameState.NotInstalled;

    [JsonPropertyName("cachedInstalledVersion")]
    public string CachedInstalledVersion { get; set; } = string.Empty;

    // Authentication settings
    [JsonPropertyName("autoLoginEnabled")] public bool AutoLoginEnabled { get; set; }

    [JsonPropertyName("lastUsername")] public string? LastUsername { get; set; }

    [JsonPropertyName("authServerUrl")] public string AuthServerUrl { get; set; } = "http://localhost:6000";
    [JsonPropertyName("newsApiUrl")] public string NewsApiUrl { get; set; } = "http://localhost:5000";

    // Game language (0=EN, 1=DE, 2=FR, 3=PL, 4=ES, 5=CZ, 6=IT, 7=TR)
    [JsonPropertyName("gameLanguage")] public int GameLanguage { get; set; } = 0;

    // Launcher/game rendering preferences
    [JsonPropertyName("fullScreen")] public bool FullScreen { get; set; } = false;

    [JsonPropertyName("graphicsMode")] public string GraphicsMode { get; set; } = "DirectX";

    [JsonPropertyName("screenSize")] public string ScreenSize { get; set; } = "1024x768";

    [JsonPropertyName("screenBitDepth")] public int ScreenBitDepth { get; set; } = 32;

    // Audio/preferences used by the custom settings popup
    [JsonPropertyName("soundFxEnabled")] public bool SoundFxEnabled { get; set; } = true;

    [JsonPropertyName("soundBgmEnabled")] public bool SoundBgmEnabled { get; set; } = true;

    [JsonPropertyName("sound3DEnabled")] public bool Sound3DEnabled { get; set; } = true;

    [JsonPropertyName("fpsLimit")] public int FpsLimit { get; set; } = 90;
}

public enum LauncherTheme
{
    Light,
    Dark,
    System
}
