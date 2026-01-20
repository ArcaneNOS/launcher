using Launcher.Models;
using Microsoft.Extensions.Logging;

namespace Launcher.Services.Gameforge;

/// <summary>
///     Factory for creating GameforgeLauncherEmulator instances with DI-provided dependencies.
/// </summary>
public class GameforgeLauncherEmulatorFactory : IGameforgeLauncherEmulatorFactory
{
    private readonly ILogger<GameforgeLauncherEmulator> _logger;
    private readonly GameforgeLauncherSettings _settings;

    public GameforgeLauncherEmulatorFactory(
        GameforgeLauncherSettings settings,
        ILogger<GameforgeLauncherEmulator> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    public IGameforgeLauncherEmulator Create(string accountName, string token, string installPath, int gameLanguage = 0)
    {
        return new GameforgeLauncherEmulator(
            accountName,
            token,
            installPath,
            gameLanguage,
            _settings,
            _logger);
    }
}