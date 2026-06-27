using Launcher.Application.Abstractions;
using Launcher.Application.Common;
using Launcher.Domain.Game;

namespace Launcher.Application.Game;

public sealed class InitializeHomeUseCase : IInitializeHomeUseCase
{
    private readonly IGameService _gameService;
    private readonly ISettingsRepository _settingsRepository;

    public InitializeHomeUseCase(
        ISettingsRepository settingsRepository,
        IGameService gameService)
    {
        _settingsRepository = settingsRepository;
        _gameService = gameService;
    }

    public async Task<ApplicationResult<GameInfo>> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var settings = await _settingsRepository.LoadAsync(cancellationToken);

        // Home initialization runs asynchronously after the window is interactive, so the player
        // can press Download before it finishes. Restoring the cached state here would then stomp
        // an already-running download back to its cached "NotInstalled"/"Ready" value while the
        // download lock is still held — leaving a dead Install button that no longer downloads.
        // Leave the live state alone whenever a file operation is in progress; CheckForUpdatesAsync
        // applies the same guard.
        if (_gameService.GameInfo.State is not (GameState.Downloading or GameState.Installing or GameState.Repairing))
        {
            _gameService.GameInfo.State = settings.CachedGameState;
            _gameService.GameInfo.InstalledVersion = settings.CachedInstalledVersion;
            _gameService.GameInfo.InstallPath = settings.InstallPath;
        }

        await _gameService.CheckForUpdatesAsync(cancellationToken);

        return ApplicationResult<GameInfo>.Ok(_gameService.GameInfo);
    }
}
