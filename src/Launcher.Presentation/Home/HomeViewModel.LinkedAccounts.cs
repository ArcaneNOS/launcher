using System.Text;
using CommunityToolkit.Mvvm.Input;
using Launcher.Application.Auth;
using Launcher.Application.Common;
using Launcher.Domain.Accounts;
using Launcher.Domain.Game;
using Microsoft.Extensions.Logging;

namespace Launcher.Presentation.ViewModels;

public partial class HomeViewModel
{
    private void UpdateSecondAccountButton()
    {
        RefreshLinkedSecondAccount();
        var isSecondAccountRunning = IsLinkedSecondAccountRunning();
        SecondAccountButtonText = isSecondAccountRunning
            ? _localization["Home.Running"]
            : _linkedSecondAccount is null
                ? _localization["Home.CreateSecondAccount"]
                : _localization["Home.PlayLinkedAccount"];

        var canUseGameState = GameInfo.State is GameState.Ready or GameState.Running;
        var capacityAvailable = GameInfo.State != GameState.Running ||
                                _gameService.RunningInstanceCount < _gameService.MaxRunningInstances;
        ShowSecondAccountButton = IsLoggedIn &&
                                  _currentAccountNumericId.HasValue &&
                                  canUseGameState;
        CanUseSecondAccount = !IsIntegrityChecking &&
                              IsLoggedIn &&
                              _currentAccountNumericId.HasValue &&
                              canUseGameState &&
                              capacityAvailable &&
                              !isSecondAccountRunning &&
                              !IsSecondAccountBusy;
    }

    private bool IsLinkedSecondAccountRunning() =>
        _linkedSecondAccount is not null && _gameService.IsAccountRunning(_linkedSecondAccount.Id);

    private void RefreshLinkedSecondAccount()
    {
        if (!_currentAccountNumericId.HasValue)
        {
            _linkedSecondAccount = null;
            return;
        }

        var savedLinkedAccount = _settings.SavedAccounts.FirstOrDefault(account =>
                account.IsLinkedAccount &&
                account.LinkedOwnerAccountId == _currentAccountNumericId.Value);
        if (savedLinkedAccount is not null)
        {
            _linkedSecondAccount = savedLinkedAccount;
            return;
        }

        if (_linkedSecondAccount?.LinkedOwnerAccountId != _currentAccountNumericId.Value)
            _linkedSecondAccount = null;
    }

    partial void OnIsSecondAccountBusyChanged(bool value)
    {
        UpdateSecondAccountButton();
    }

    [RelayCommand]
    private async Task SecondAccountAsync()
    {
        if (!CanUseSecondAccount || !_currentAccountNumericId.HasValue)
            return;

        ClearError();
        IsSecondAccountBusy = true;
        try
        {
            AuthResult? linkedAuthentication = null;
            LauncherAccountProfile? linkedAccount = _linkedSecondAccount;
            if (linkedAccount is null)
            {
                var username = _userDialogService.PromptText(
                    _localization["Home.CreateSecondAccountTitle"],
                    _localization["Home.CreateSecondAccountPrompt"],
                    BuildSuggestedLinkedUsername(ResolveOwnerUsernameForLinkedAccount()));
                if (string.IsNullOrWhiteSpace(username))
                    return;

                var createResult = await CreateLinkedAccountWithSessionRefreshAsync(username);
                if (!createResult.Success)
                {
                    var message = createResult.Error?.Message ?? _localization["Login.ConnectionError"];
                    SetError(message);
                    _userDialogService.ShowWarning(_localization["Home.CreateSecondAccountTitle"], message);
                    return;
                }

                linkedAuthentication = createResult.Value;
                _settings = await _settingsRepository.LoadAsync(CancellationToken.None);
                RefreshLinkedSecondAccount();
                linkedAccount = _linkedSecondAccount;
                if (linkedAccount is null)
                {
                    linkedAccount = CreateRuntimeLinkedAccountProfile(
                        linkedAuthentication,
                        username,
                        _currentAccountNumericId.Value);
                    _linkedSecondAccount = linkedAccount;
                }

                UpdateSecondAccountButton();
                return;
            }

            var result = await _playGameUseCase.ExecuteAsync(
                null,
                linkedAccount?.DisplayName,
                linkedAccount?.Id,
                linkedAccount?.AccountId);

            if (!result.Success)
            {
                SetError(GetDisplayErrorMessage(result.Error?.Code, result.Error?.Message));
                return;
            }

            GameInfo = result.Value.GameInfo;
            UpdatePlayButton();
            UpdateSecondAccountButton();
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
            _userDialogService.ShowWarning(_localization["Home.CreateSecondAccountTitle"], ex.Message);
        }
        finally
        {
            IsSecondAccountBusy = false;
        }
    }

    private async Task<ApplicationResult<AuthResult>> CreateLinkedAccountWithSessionRefreshAsync(string username)
    {
        var createResult = await _createLinkedAccountUseCase.ExecuteAsync(
            _currentToken ?? string.Empty,
            _currentAccountNumericId!.Value,
            username);

        if (createResult.Success || !ShouldRefreshOwnerSessionForLinkedAccount(createResult.Error?.Code))
            return createResult;

        var refreshed = await RefreshCurrentAccountSessionAsync();
        if (!refreshed)
            return createResult;

        return await _createLinkedAccountUseCase.ExecuteAsync(
            _currentToken ?? string.Empty,
            _currentAccountNumericId.Value,
            username);
    }

    private static bool ShouldRefreshOwnerSessionForLinkedAccount(string? errorCode)
    {
        return string.Equals(errorCode, "Auth.SessionExpired", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(errorCode, "Auth.InvalidResponse", StringComparison.OrdinalIgnoreCase);
    }

    private async Task SyncLinkedSecondAccountAsync()
    {
        if (!IsLoggedIn ||
            string.IsNullOrWhiteSpace(_currentToken) ||
            !_currentAccountNumericId.HasValue)
        {
            return;
        }

        try
        {
            var result = await _createLinkedAccountUseCase.SyncExistingAsync(
                _currentToken,
                _currentAccountNumericId.Value);
            if (!result.Success)
                return;

            _settings = await _settingsRepository.LoadAsync(CancellationToken.None);
            RefreshLinkedSecondAccount();
            UpdateSecondAccountButton();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Syncing the linked second account failed");
        }
    }

    private static string BuildSuggestedLinkedUsername(string ownerUsername)
    {
        var source = string.IsNullOrWhiteSpace(ownerUsername) ? "account" : ownerUsername.Trim();
        var builder = new StringBuilder(source.Length);
        foreach (char character in source)
        {
            if (char.IsLetterOrDigit(character) || character is '_' or '-')
                builder.Append(character);
        }

        if (builder.Length == 0)
            builder.Append("account");

        if (builder.Length > 47)
            builder.Length = 47;

        return $"{builder}_2";
    }

    private string ResolveOwnerUsernameForLinkedAccount()
    {
        if (!string.IsNullOrWhiteSpace(LoggedInUsername))
            return LoggedInUsername;

        if (!string.IsNullOrWhiteSpace(_settings.LastUsername))
            return _settings.LastUsername;

        if (!string.IsNullOrWhiteSpace(Username))
            return Username;

        return "account";
    }

    private static LauncherAccountProfile CreateRuntimeLinkedAccountProfile(
        AuthResult authentication,
        string requestedUsername,
        long ownerAccountId)
    {
        var username = authentication.AccountName ?? requestedUsername.Trim();
        var accountSlotId = authentication.AccountSlotId ??
                            LauncherAccountProfile.CreateStableId(authentication.AccountId, username);
        return LauncherAccountProfile.FromCredentials(
            accountSlotId,
            username,
            username,
            authentication.AccountId,
            isLinkedAccount: true,
            linkedOwnerAccountId: ownerAccountId);
    }
}
