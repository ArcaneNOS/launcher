namespace Launcher.Infrastructure.Gameforge;

/// <summary>
/// Settings for the Gameforge launcher emulator.
/// </summary>
public class GameforgeLauncherSettings
{
    // Renamed pipe so the emulator never collides with the real Gameforge launcher. The Arcane game
    // client's gf bootstrap must be patched/configured to connect to this same name (see client patch),
    // otherwise gf init fails ("gf Init failed!").
    public string PipeName { get; set; } = "ArcaneClientJSONRPC";

    // IMPORTANT: this GUID is *deliberately* not the real Gameforge NosTale appId
    // (d3b2a0c1-f0d0-4888-ae0b-1c5e1febdafb). gameforge_api.dll resolves the gameforge_client_api.dll
    // load path from HKLM\...\Uninstall\{appId}_is1\InstallLocation; the real appId points at
    // C:\Program Files (x86)\GameforgeClient (the genuine, signed DLL that opens
    // \\.\pipe\GameforgeClientJSONRPC). By using a custom GUID with *no* _is1 key, the lookup misses,
    // the install dir is empty, and gameforge_api.dll falls back to a bare LoadLibraryW("gameforge_client_api.dll")
    // which Windows resolves from the game folder FIRST. We ship a patched copy in the game folder whose
    // pipe name is "ArcaneClientJSONRPC", so the Arcane client connects to OUR pipe while the real
    // Gameforge launcher (real appId -> PF DLL -> GameforgeClientJSONRPC) keeps working untouched.
    // The appId only drives DLL resolution; the gf session uses _TNT_SESSION_ID, which we control.
    public string ClientApplicationId { get; set; } = "3065f2bd-fee1-4c8e-819b-7a62dc613ecf";
    public int PipeReadyTimeoutMs { get; set; } = 5000;
    public int ConnectionTimeoutMs { get; set; } = 30000;
    public int DisposeTimeoutMs { get; set; } = 2000;

    // Do not kill the real Gameforge launcher (gfclient.exe): killing it was the reason the Arcane
    // launcher could not run alongside the Gameforge launcher. This (not renaming the pipe) is what
    // lets both stay open at once.
    public bool KillGameforgeClient { get; set; } = false;
    public string GameExecutable { get; set; } = "NostaleClientX.exe";
}
