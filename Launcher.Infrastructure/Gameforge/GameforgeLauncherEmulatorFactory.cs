using Microsoft.Extensions.Logging;

namespace Launcher.Infrastructure.Gameforge;

/// <summary>
///     Factory for creating GameforgeLauncherEmulator instances with DI-provided dependencies.
/// </summary>
public class GameforgeLauncherEmulatorFactory : IGameforgeLauncherEmulatorFactory
{
    private readonly ILogger<GameforgeLauncherEmulator> _logger;
    private readonly GameforgePipeServerHost _pipeServerHost;
    private readonly GameforgeSessionRegistry _sessionRegistry;
    private readonly GameforgeLauncherSettings _settings;

    public GameforgeLauncherEmulatorFactory(
        GameforgeLauncherSettings settings,
        GameforgeSessionRegistry sessionRegistry,
        GameforgePipeServerHost pipeServerHost,
        ILogger<GameforgeLauncherEmulator> logger)
    {
        _settings = settings;
        _sessionRegistry = sessionRegistry;
        _pipeServerHost = pipeServerHost;
        _logger = logger;
    }

    public IGameforgeLauncherEmulator Create(
        string accountName,
        string token,
        string installPath,
        int gameLanguage = 0,
        string? gameExecutable = null,
        string? lifetimePipeName = null)
    {
        return new GameforgeLauncherEmulator(
            accountName,
            token,
            installPath,
            gameLanguage,
            CopySettings(gameExecutable),
            _sessionRegistry,
            _pipeServerHost,
            _logger,
            lifetimePipeName);
    }

    private GameforgeLauncherSettings CopySettings(string? gameExecutable)
    {
        return new GameforgeLauncherSettings
        {
            PipeName = _settings.PipeName,
            ClientApplicationId = _settings.ClientApplicationId,
            PipeReadyTimeoutMs = _settings.PipeReadyTimeoutMs,
            ConnectionTimeoutMs = _settings.ConnectionTimeoutMs,
            DisposeTimeoutMs = _settings.DisposeTimeoutMs,
            KillGameforgeClient = _settings.KillGameforgeClient,
            GameExecutable = string.IsNullOrWhiteSpace(gameExecutable)
                ? _settings.GameExecutable
                : gameExecutable
        };
    }
}
