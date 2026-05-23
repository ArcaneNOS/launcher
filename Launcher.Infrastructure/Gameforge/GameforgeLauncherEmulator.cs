using System.Diagnostics;
using Launcher.Infrastructure.Game;
using Microsoft.Extensions.Logging;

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
