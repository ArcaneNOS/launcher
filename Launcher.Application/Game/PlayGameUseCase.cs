using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Application.Common;
using Launcher.Domain.Accounts;
using Launcher.Domain.Game;

namespace Launcher.Application.Game;

public sealed class PlayGameUseCase : IPlayGameUseCase
{
    private readonly IAuthGateway _authGateway;
    private readonly IAuthTokenValidator _authTokenValidator;
    private readonly ICredentialStore _credentialStore;
    private readonly IGameService _gameService;
    private readonly IHeartbeatClient _heartbeatClient;

    public PlayGameUseCase(
        IGameService gameService,
        IAuthTokenValidator authTokenValidator,
        ICredentialStore credentialStore,
        IAuthGateway authGateway,
        IHeartbeatClient heartbeatClient)
    {
        _gameService = gameService;
        _authTokenValidator = authTokenValidator;
        _credentialStore = credentialStore;
        _authGateway = authGateway;
        _heartbeatClient = heartbeatClient;
    }

    public async Task<ApplicationResult<PlayGameResult>> ExecuteAsync(
        string? token = null,
        string? accountName = null,
        string? accountId = null,
        long? accountNumericId = null,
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
            case GameState.Running when _gameService.RunningInstanceCount < _gameService.MaxRunningInstances:
                // Clicking Play (or "play second account") re-checks for game updates first. Only do this
                // when no instance is running: a running instance keeps the game files in use (they can't
                // be patched) and has already validated them, and re-checking would overwrite the Running
                // state the instance-limit routing relies on. If an update is found, apply it and stop here
                // (the player clicks Play again to launch the updated build, matching the UpdateAvailable
                // path); if the install went missing, install it. A failed check (e.g. CDN unreachable)
                // leaves the state Ready/Error and falls through to launching the installed game rather
                // than blocking it.
                if (_gameService.RunningInstanceCount == 0)
                {
                    var updateAvailable = await _gameService.CheckForUpdatesAsync(cancellationToken);
                    if (updateAvailable)
                    {
                        await _gameService.UpdateGameAsync(null, cancellationToken);
                        break;
                    }

                    if (_gameService.GameInfo.State == GameState.NotInstalled)
                    {
                        await _gameService.InstallGameAsync(null, cancellationToken);
                        break;
                    }
                }

                var launchToken = token;
                var launchAccountName = accountName;
                var launchAccountId = accountId;
                var launchAccountNumericId = accountNumericId;

                var tokenExpired = _authTokenValidator.IsExpired(launchToken);
                var shouldRefreshToken = tokenExpired || _authTokenValidator.ShouldRefresh(launchToken);

                if (shouldRefreshToken)
                {
                    var credentials = await _credentialStore.LoadAsync(launchAccountId, cancellationToken);
                    if (credentials is null)
                    {
                        if (tokenExpired)
                        {
                            return ApplicationResult<PlayGameResult>.Fail(
                                "Auth.SessionExpired",
                                "Your session has expired. Please sign in again.");
                        }
                    }
                    else
                    {
                        refreshedAuthentication = await AuthenticateSavedCredentialsAsync(
                            credentials,
                            cancellationToken);

                        if (!refreshedAuthentication.Success)
                        {
                            if (tokenExpired)
                            {
                                return ApplicationResult<PlayGameResult>.Fail(
                                    refreshedAuthentication.ErrorCode ?? "Auth.SessionExpired",
                                    refreshedAuthentication.ErrorMessage ?? "Your session has expired. Please sign in again.");
                            }

                            refreshedAuthentication = null;
                        }
                        else
                        {
                            ApplyAuthenticationForLaunch(
                                refreshedAuthentication,
                                credentials,
                                ref launchToken,
                                ref launchAccountName,
                                ref launchAccountId,
                                ref launchAccountNumericId);
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(launchToken))
                {
                    return ApplicationResult<PlayGameResult>.Fail(
                        "Auth.SessionExpired",
                        "Your session has expired. Please sign in again.");
                }

                var heartbeatAccepted = await _heartbeatClient.PulseAsync(launchToken, cancellationToken);
                if (!heartbeatAccepted)
                {
                    if (refreshedAuthentication is null)
                    {
                        var credentials = await _credentialStore.LoadAsync(launchAccountId, cancellationToken);
                        if (credentials is not null)
                        {
                            var retryAuthentication = await AuthenticateSavedCredentialsAsync(
                                credentials,
                                cancellationToken);
                            if (retryAuthentication.Success)
                            {
                                refreshedAuthentication = retryAuthentication;
                                ApplyAuthenticationForLaunch(
                                    refreshedAuthentication,
                                    credentials,
                                    ref launchToken,
                                    ref launchAccountName,
                                    ref launchAccountId,
                                    ref launchAccountNumericId);
                                if (!string.IsNullOrWhiteSpace(launchToken))
                                    heartbeatAccepted = await _heartbeatClient.PulseAsync(launchToken, cancellationToken);
                            }
                        }
                    }

                    if (!heartbeatAccepted)
                    {
                        return ApplicationResult<PlayGameResult>.Fail(
                            "Auth.HeartbeatFailed",
                            "Unable to validate the launcher session. Please sign in again.");
                    }
                }

                if (string.IsNullOrWhiteSpace(launchToken))
                {
                    return ApplicationResult<PlayGameResult>.Fail(
                        "Auth.SessionExpired",
                        "Your session has expired. Please sign in again.");
                }

                _heartbeatClient.Start(launchToken);

                await _gameService.LaunchGameAsync(
                    launchToken,
                    launchAccountName,
                    launchAccountId,
                    launchAccountNumericId);
                break;
            case GameState.Running:
                return ApplicationResult<PlayGameResult>.Fail(
                    "Game.InstanceLimitReached",
                    "The maximum number of running game instances has been reached.");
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

    private async Task<AuthResult> AuthenticateSavedCredentialsAsync(
        SavedCredentials credentials,
        CancellationToken cancellationToken)
    {
        var authentication = await _authGateway.AuthenticateAsync(
            credentials.Username,
            credentials.Password,
            cancellationToken);
        return authentication.Success
            ? authentication.WithAccountSlotId(
                authentication.AccountSlotId ??
                (authentication.AccountId.HasValue
                    ? LauncherAccountProfile.CreateStableId(authentication.AccountId, credentials.Username)
                    : credentials.AccountId))
            : authentication;
    }

    private static void ApplyAuthenticationForLaunch(
        AuthResult authentication,
        SavedCredentials credentials,
        ref string? launchToken,
        ref string? launchAccountName,
        ref string? launchAccountId,
        ref long? launchAccountNumericId)
    {
        launchToken = authentication.Token;
        launchAccountName = authentication.AccountName ?? credentials.DisplayName;
        launchAccountId = authentication.AccountSlotId ?? credentials.AccountId;
        launchAccountNumericId = authentication.AccountId ?? credentials.AccountNumericId;
    }
}
