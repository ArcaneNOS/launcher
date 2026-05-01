using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Application.Common;
using Launcher.Domain.Game;

namespace Launcher.Application.Game;

public sealed class PlayGameUseCase : IPlayGameUseCase
{
    private readonly IAuthGateway _authGateway;
    private readonly IAuthTokenValidator _authTokenValidator;
    private readonly ICredentialStore _credentialStore;
    private readonly IGameService _gameService;

    public PlayGameUseCase(
        IGameService gameService,
        IAuthTokenValidator authTokenValidator,
        ICredentialStore credentialStore,
        IAuthGateway authGateway)
    {
        _gameService = gameService;
        _authTokenValidator = authTokenValidator;
        _credentialStore = credentialStore;
        _authGateway = authGateway;
    }

    public async Task<ApplicationResult<PlayGameResult>> ExecuteAsync(
        string? token = null,
        string? accountName = null,
        CancellationToken cancellationToken = default)
    {
        AuthResult? refreshedAuthentication = null;

        switch (_gameService.GameInfo.State)
        {
            case GameState.NotInstalled:
                await _gameService.InstallGameAsync(null, cancellationToken);
                break;
            case GameState.UpdateAvailable:
                await _gameService.UpdateGameAsync(null, cancellationToken);
                break;
            case GameState.Ready:
                var launchToken = token;
                var launchAccountName = accountName;

                if (_authTokenValidator.IsExpired(launchToken))
                {
                    var credentials = await _credentialStore.LoadAsync(cancellationToken);
                    if (credentials is null)
                    {
                        return ApplicationResult<PlayGameResult>.Fail(
                            "Auth.SessionExpired",
                            "Your session has expired. Please sign in again.");
                    }

                    refreshedAuthentication = await _authGateway.AuthenticateAsync(
                        credentials.Username,
                        credentials.Password,
                        cancellationToken);

                    if (!refreshedAuthentication.Success)
                    {
                        return ApplicationResult<PlayGameResult>.Fail(
                            refreshedAuthentication.ErrorCode ?? "Auth.SessionExpired",
                            refreshedAuthentication.ErrorMessage ?? "Your session has expired. Please sign in again.");
                    }

                    launchToken = refreshedAuthentication.Token;
                    launchAccountName = refreshedAuthentication.AccountName ?? credentials.Username;
                }

                await _gameService.LaunchGameAsync(launchToken, launchAccountName);
                break;
            case GameState.Error:
                await _gameService.RepairGameAsync(null, cancellationToken);
                break;
            default:
                return ApplicationResult<PlayGameResult>.Fail(
                    "Game.ActionUnavailable",
                    "The selected game action is not available.");
        }

        return ApplicationResult<PlayGameResult>.Ok(
            new PlayGameResult(_gameService.GameInfo, refreshedAuthentication));
    }
}
