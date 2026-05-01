namespace Launcher.Domain.Game;

public sealed class GameInfo
{
    public long InstalledSize { get; set; }
    public string InstalledVersion { get; set; } = string.Empty;
    public string InstallPath { get; set; } = string.Empty;
    public DateTime? LastPlayed { get; set; }
    public string LatestVersion { get; set; } = string.Empty;
    public string Name { get; set; } = ArcaneProduct.GameName;
    public GameState State { get; set; } = GameState.NotInstalled;
}
