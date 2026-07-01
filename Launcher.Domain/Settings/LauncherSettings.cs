using System.Text.Json.Serialization;
using Launcher.Domain.Accounts;
using Launcher.Domain;
using Launcher.Domain.Game;

namespace Launcher.Domain.Settings;

public sealed class LauncherSettings
{
    [JsonPropertyName("installPath")] public string InstallPath { get; set; } = ArcaneProduct.DefaultGameInstallPath;
    [JsonPropertyName("theme")] public LauncherTheme Theme { get; set; } = LauncherTheme.Dark;
    [JsonPropertyName("language")] public string Language { get; set; } = string.Empty;
    [JsonPropertyName("autoUpdate")] public bool AutoUpdate { get; set; } = true;
#if LOCALHOST
    [JsonPropertyName("gameUpdatesEnabled")] public bool GameUpdatesEnabled { get; set; } = false;
#else
    [JsonPropertyName("gameUpdatesEnabled")] public bool GameUpdatesEnabled { get; set; } = true;
#endif
    [JsonPropertyName("minimizeToTray")] public bool MinimizeToTray { get; set; } = true;
    [JsonPropertyName("maxDownloadSpeed")] public long MaxDownloadSpeedBytesPerSecond { get; set; }
    [JsonPropertyName("parallelDownloads")] public int ParallelDownloads { get; set; } = 4;
    [JsonPropertyName("cachedGameState")] public GameState CachedGameState { get; set; } = GameState.NotInstalled;
    [JsonPropertyName("cachedInstalledVersion")] public string CachedInstalledVersion { get; set; } = string.Empty;

    /// <summary>
    ///     Legacy setting kept for compatibility with existing settings files. The launcher no
    ///     longer runs an automatic full integrity sweep during the normal startup/update path.
    /// </summary>
    [JsonPropertyName("verifiedIntegrityGeneration")] public int VerifiedIntegrityGeneration { get; set; }
    [JsonPropertyName("autoLoginEnabled")] public bool AutoLoginEnabled { get; set; }
    [JsonPropertyName("lastUsername")] public string? LastUsername { get; set; }
    [JsonPropertyName("selectedAccountId")] public string? SelectedAccountId { get; set; }
    [JsonPropertyName("savedAccounts")] public List<LauncherAccountProfile> SavedAccounts { get; set; } = new();
#if LOCALHOST
    [JsonPropertyName("authServerUrl")] public string AuthServerUrl { get; set; } = "http://127.0.0.1:6000";
    [JsonPropertyName("newsApiUrl")] public string NewsApiUrl { get; set; } = string.Empty;
    [JsonPropertyName("newsManifestUrl")] public string NewsManifestUrl { get; set; } = string.Empty;
#else
    [JsonPropertyName("authServerUrl")] public string AuthServerUrl { get; set; } = "http://148.251.9.172:6000";
    [JsonPropertyName("newsApiUrl")] public string NewsApiUrl { get; set; } = "https://api.arcanegn.com";
    [JsonPropertyName("newsManifestUrl")] public string NewsManifestUrl { get; set; } = "https://cdn.arcanegn.com/launcher/news/news.v1.json";
#endif
    [JsonPropertyName("fullScreen")] public bool FullScreen { get; set; }
    [JsonPropertyName("graphicsMode")] public string GraphicsMode { get; set; } = "DirectX";
    [JsonPropertyName("screenSize")] public string ScreenSize { get; set; } = "1024x768";
    [JsonPropertyName("screenBitDepth")] public int ScreenBitDepth { get; set; } = 32;
    [JsonPropertyName("soundFxEnabled")] public bool SoundFxEnabled { get; set; } = true;
    [JsonPropertyName("soundBgmEnabled")] public bool SoundBgmEnabled { get; set; } = true;
    [JsonPropertyName("sound3DEnabled")] public bool Sound3DEnabled { get; set; } = true;
    [JsonPropertyName("fpsLimit")] public int FpsLimit { get; set; } = 90;
}
