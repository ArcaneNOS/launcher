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
        _gameService.GameInfo.State = settings.CachedGameState;
        _gameService.GameInfo.InstalledVersion = settings.CachedInstalledVersion;
        _gameService.GameInfo.InstallPath = settings.InstallPath;

        await _gameService.CheckForUpdatesAsync(cancellationToken);

        return ApplicationResult<GameInfo>.Ok(_gameService.GameInfo);
    }
}
