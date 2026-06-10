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
    [JsonPropertyName("gameUpdatesEnabled")] public bool GameUpdatesEnabled { get; set; } = true;
    [JsonPropertyName("minimizeToTray")] public bool MinimizeToTray { get; set; } = true;
    [JsonPropertyName("maxDownloadSpeed")] public long MaxDownloadSpeedBytesPerSecond { get; set; }
    [JsonPropertyName("parallelDownloads")] public int ParallelDownloads { get; set; } = 4;
    [JsonPropertyName("cachedGameState")] public GameState CachedGameState { get; set; } = GameState.NotInstalled;
    [JsonPropertyName("cachedInstalledVersion")] public string CachedInstalledVersion { get; set; } = string.Empty;

    /// <summary>
    ///     Generation of the last completed one-time full integrity sweep. Compared against
    ///     a constant in the home view model; bump that constant to force a new sweep for
    ///     every install (e.g. after a corruption-causing launcher bug is fixed).
    /// </summary>
    [JsonPropertyName("verifiedIntegrityGeneration")] public int VerifiedIntegrityGeneration { get; set; }
    [JsonPropertyName("autoLoginEnabled")] public bool AutoLoginEnabled { get; set; }
    [JsonPropertyName("lastUsername")] public string? LastUsername { get; set; }
    [JsonPropertyName("selectedAccountId")] public string? SelectedAccountId { get; set; }
    [JsonPropertyName("savedAccounts")] public List<LauncherAccountProfile> SavedAccounts { get; set; } = new();
    [JsonPropertyName("authServerUrl")] public string AuthServerUrl { get; set; } = "http://100.123.171.42:6000";
    [JsonPropertyName("newsApiUrl")] public string NewsApiUrl { get; set; } = "http://100.123.171.42:5000";
    [JsonPropertyName("newsManifestUrl")] public string NewsManifestUrl { get; set; } = "https://cdn.arcanegn.com/launcher/news/news.v1.json";
    [JsonPropertyName("gameLanguage")] public int GameLanguage { get; set; }
    [JsonPropertyName("fullScreen")] public bool FullScreen { get; set; }
    [JsonPropertyName("graphicsMode")] public string GraphicsMode { get; set; } = "DirectX";
    [JsonPropertyName("screenSize")] public string ScreenSize { get; set; } = "1024x768";
    [JsonPropertyName("screenBitDepth")] public int ScreenBitDepth { get; set; } = 32;
    [JsonPropertyName("soundFxEnabled")] public bool SoundFxEnabled { get; set; } = true;
    [JsonPropertyName("soundBgmEnabled")] public bool SoundBgmEnabled { get; set; } = true;
    [JsonPropertyName("sound3DEnabled")] public bool Sound3DEnabled { get; set; } = true;
    [JsonPropertyName("fpsLimit")] public int FpsLimit { get; set; } = 90;
}
