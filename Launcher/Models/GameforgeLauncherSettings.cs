namespace Launcher.Models;

/// <summary>
///     Settings for the Gameforge launcher emulator.
/// </summary>
public class GameforgeLauncherSettings
{
    /// <summary>
    ///     The name of the named pipe used for JSON-RPC communication.
    /// </summary>
    public string PipeName { get; set; } = "GameforgeClientJSONRPC";

    /// <summary>
    ///     The client application ID used by the Gameforge launcher.
    /// </summary>
    public string ClientApplicationId { get; set; } = "d3b2a0c1-f0d0-4888-ae0b-1c5e1febdafb";

    /// <summary>
    ///     Timeout in milliseconds to wait for the pipe server to be ready.
    /// </summary>
    public int PipeReadyTimeoutMs { get; set; } = 5000;

    /// <summary>
    ///     Timeout in milliseconds to wait for a client connection.
    /// </summary>
    public int ConnectionTimeoutMs { get; set; } = 30000;

    /// <summary>
    ///     Timeout in milliseconds to wait for the pipe listener to exit on dispose.
    /// </summary>
    public int DisposeTimeoutMs { get; set; } = 2000;

    /// <summary>
    ///     Whether to kill the Gameforge client before launching.
    /// </summary>
    public bool KillGameforgeClient { get; set; } = true;

    /// <summary>
    ///     The name of the game executable.
    /// </summary>
    public string GameExecutable { get; set; } = "NostaleClientX.exe";
}