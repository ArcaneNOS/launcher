using Launcher.Application.Abstractions;
using Launcher.Application.Common;
using Launcher.Domain.Game;

namespace Launcher.Application.Game;

public sealed class PlayGameUseCase : IPlayGameUseCase
{
    private readonly IGameService _gameService;

    public PlayGameUseCase(IGameService gameService)
    {
        _gameService = gameService;
    }

    public async Task<ApplicationResult<GameInfo>> ExecuteAsync(
        string? token = null,
        string? accountName = null,
        CancellationToken cancellationToken = default)
    {
        switch (_gameService.GameInfo.State)
        {
            case GameState.NotInstalled:
                await _gameService.InstallGameAsync(null, cancellationToken);
                break;
            case GameState.UpdateAvailable:
                await _gameService.UpdateGameAsync(null, cancellationToken);
                break;
            case GameState.Ready:
                await _gameService.LaunchGameAsync(token, accountName);
                break;
            case GameState.Error:
                await _gameService.RepairGameAsync(null, cancellationToken);
                break;
            default:
                return ApplicationResult<GameInfo>.Fail(
                    "Game.ActionUnavailable",
                    "The selected game action is not available.");
        }

        return ApplicationResult<GameInfo>.Ok(_gameService.GameInfo);
    }
}
