using CommunityToolkit.Mvvm.ComponentModel;

namespace Launcher.Models;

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

public partial class GameInfo : ObservableObject
{
    [ObservableProperty] private long _installedSize;
    [ObservableProperty] private string _installedVersion = string.Empty;
    [ObservableProperty] private string _installPath = string.Empty;
    [ObservableProperty] private DateTime? _lastPlayed;
    [ObservableProperty] private string _latestVersion = string.Empty;
    [ObservableProperty] private string _name = "MythicTale";
    [ObservableProperty] private GameState _state = GameState.NotInstalled;
}