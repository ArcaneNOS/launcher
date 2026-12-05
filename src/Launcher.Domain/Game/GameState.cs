namespace Launcher.Domain.Game;

public enum GameState
{
    NotInstalled,
    UpdateAvailable,
    Downloading,
    Installing,
    Ready,
    Running,
    Repairing,
    Error
}
