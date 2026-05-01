namespace Launcher.Infrastructure.Gameforge;

/// <summary>
/// Settings for the Gameforge launcher emulator.
/// </summary>
public class GameforgeLauncherSettings
{
    public string PipeName { get; set; } = "GameforgeClientJSONRPC";
    public string ClientApplicationId { get; set; } = "d3b2a0c1-f0d0-4888-ae0b-1c5e1febdafb";
    public int PipeReadyTimeoutMs { get; set; } = 5000;
    public int ConnectionTimeoutMs { get; set; } = 30000;
    public int DisposeTimeoutMs { get; set; } = 2000;
    public bool KillGameforgeClient { get; set; } = true;
    public string GameExecutable { get; set; } = "NostaleClientX.exe";
}
