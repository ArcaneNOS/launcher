using System.Diagnostics;
using Launcher.Infrastructure.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Launcher.Infrastructure.Gameforge;

/// <summary>
///     Represents one registered Gameforge launcher session for one game process.
/// </summary>
public sealed class GameforgeLauncherEmulator : IGameforgeLauncherEmulator
{
    private readonly string _accountName;
    private readonly int _gameLanguage;
    private readonly GameforgePipeServerHost _pipeServerHost;
    private readonly string _installPath;
    private readonly ILogger<GameforgeLauncherEmulator> _logger;
    private readonly string? _lifetimePipeName;
    private readonly GameforgeSessionRegistry _sessionRegistry;
    private readonly GameforgeLauncherSettings _settings;
    private bool _disposed;

    public GameforgeLauncherEmulator(
        string accountName,
        string token,
        string installPath,
        int gameLanguage,
        GameforgeLauncherSettings settings,
        GameforgeSessionRegistry sessionRegistry,
        GameforgePipeServerHost pipeServerHost,
        ILogger<GameforgeLauncherEmulator> logger,
        string? lifetimePipeName = null)
    {
        _accountName = accountName;
        _installPath = installPath;
        _gameLanguage = gameLanguage;
        _settings = settings;
        _sessionRegistry = sessionRegistry;
        _pipeServerHost = pipeServerHost;
        _logger = logger;
        _lifetimePipeName = lifetimePipeName;

        SessionId = Guid.NewGuid().ToString();
        _sessionRegistry.Register(new GameforgeSessionInfo(SessionId, accountName, token));
    }

    public event EventHandler<ClientConnectedEventArgs>? ClientConnected
    {
        add { }
        remove { }
    }

    public event EventHandler<JsonRpcRequestEventArgs>? RequestReceived
    {
        add { }
        remove { }
    }

    public event EventHandler<EmulatorErrorEventArgs>? ErrorOccurred
    {
        add { }
        remove { }
    }

    public string SessionId { get; }
    public bool IsReady => true;

    public Task<Process?> LaunchAsync(CancellationToken cancellationToken = default)
    {
        var exePath = Path.Combine(_installPath, _settings.GameExecutable);
        if (!File.Exists(exePath))
            throw new FileNotFoundException("Game executable not found", exePath);

        _pipeServerHost.EnsureStarted();

        EnsureClientApiInstallLocation();

        if (_settings.KillGameforgeClient)
            KillGameforgeClient();

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = $"gf {_gameLanguage}",
            WorkingDirectory = _installPath,
            UseShellExecute = false
        };
        psi.Environment["_TNT_CLIENT_APPLICATION_ID"] = _settings.ClientApplicationId;
        psi.Environment["_TNT_SESSION_ID"] = SessionId;
        psi.Environment["ARCANE_CLIENT_EXECUTABLE_NAME"] = _settings.GameExecutable;
        if (!string.IsNullOrWhiteSpace(_lifetimePipeName))
            psi.Environment[GameClientLifetimePipeMonitor.EnvironmentVariableName] = _lifetimePipeName;

        _logger.LogInformation(
            "Launching {Executable} for {Account} with Gameforge session {SessionId}",
            exePath,
            _accountName,
            SessionId);

        var process = Process.Start(psi);
        if (process is not null)
            _sessionRegistry.AttachProcess(SessionId, process.Id);

        return Task.FromResult(process);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _sessionRegistry.Unregister(SessionId);
    }

    /// <summary>
    ///     Points gameforge_api.dll at our game folder so it loads the *patched* gameforge_client_api.dll
    ///     (which opens \\.\pipe\ArcaneClientJSONRPC) instead of the real one in Program Files.
    ///
    ///     gameforge_api.dll resolves the DLL load path from
    ///     HKLM\SOFTWARE\...\Uninstall\{ClientApplicationId}_is1\InstallLocation, then loads
    ///     "&lt;InstallLocation&gt;/gameforge_client_api.dll" by ABSOLUTE path. NostaleClientX hardens its DLL
    ///     search, so the bare-name fallback (empty InstallLocation) never resolves from the game folder —
    ///     hence we must supply an absolute path here. We deliberately use a custom ClientApplicationId GUID
    ///     (NOT the real Gameforge one) so this key is ours alone and the real Gameforge client keeps using
    ///     its own key -> its own PF DLL -> \\.\pipe\GameforgeClientJSONRPC. Both coexist.
    ///
    ///     The 32-bit registry view is required because the game (and gameforge_api.dll) are 32-bit and read
    ///     from the WOW6432Node hive. Requires elevation (the launcher manifest is requireAdministrator).
    /// </summary>
    private void EnsureClientApiInstallLocation()
    {
        var subKey =
            $@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{{{_settings.ClientApplicationId}}}_is1";
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var key = hklm.CreateSubKey(subKey, writable: true);
            var current = key.GetValue("InstallLocation") as string;
            if (!string.Equals(current, _installPath, StringComparison.OrdinalIgnoreCase))
            {
                key.SetValue("InstallLocation", _installPath, RegistryValueKind.String);
                _logger.LogInformation(
                    "Set gameforge_client_api.dll InstallLocation -> {InstallPath} (key {SubKey})",
                    _installPath,
                    subKey);
            }
        }
        catch (Exception ex)
        {
            // If this fails (e.g. not elevated), gf init will fail with "gf init failed!" because the
            // patched DLL won't be found. Surface it loudly rather than silently launching a broken client.
            _logger.LogError(
                ex,
                "Failed to set InstallLocation registry key {SubKey}; the game will not find the patched gameforge_client_api.dll",
                subKey);
        }
    }

    private void KillGameforgeClient()
    {
        try
        {
            foreach (var proc in Process.GetProcessesByName("gfclient"))
            {
                _logger.LogInformation("Killing gfclient.exe: {ProcessId}", proc.Id);
                proc.Kill();
                proc.WaitForExit(5000);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not kill gfclient");
        }
    }
}
