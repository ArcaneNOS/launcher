namespace Launcher.Infrastructure.Gameforge;

/// <summary>
/// Settings for the Gameforge launcher emulator.
/// </summary>
public class GameforgeLauncherSettings
{
    // Arcane-specific pipe name so the emulator never collides with the real Gameforge launcher's
    // pipes (it uses GameforgeClientService*/GameforgeClientDaemon). The Arcane game client does not
    // connect to this pipe by name (verified: no pipe name/CreateNamedPipe in NostaleClientX.exe nor
    // in arcane_sdk_dll.dll), so renaming requires no client patch.
    public string PipeName { get; set; } = "ArcaneClientJSONRPC";
    public string ClientApplicationId { get; set; } = "d3b2a0c1-f0d0-4888-ae0b-1c5e1febdafb";
    public int PipeReadyTimeoutMs { get; set; } = 5000;
    public int ConnectionTimeoutMs { get; set; } = 30000;
    public int DisposeTimeoutMs { get; set; } = 2000;

    // Do not kill the real Gameforge launcher (gfclient.exe): killing it was the reason the Arcane
    // launcher could not run alongside the Gameforge launcher. They use different pipe names, so both
    // can stay open at once.
    public bool KillGameforgeClient { get; set; } = false;
    public string GameExecutable { get; set; } = "NostaleClientX.exe";
}
