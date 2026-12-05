using CommunityToolkit.Mvvm.Input;
using Launcher.Application.Auth;
using Microsoft.Extensions.Logging;

namespace Launcher.Presentation.ViewModels;

public partial class HomeViewModel
{
    public string LoginButtonText => IsLoggingIn
        ? _localization["Login.LoggingIn"]
        : _localization["Login.Login"];

    private void OnSessionInvalidated(object? sender, string message)
    {
        if (IsTransientHeartbeatFailure(message))
        {
            _uiDispatcher.Invoke(() =>
            {
                SetError(RetryLaterErrorMessage);
                UpdatePlayButton();
                UpdateSecondAccountButton();
            });
            return;
        }

        _ = RecoverInvalidatedSessionAsync(message);
    }

    private async Task RecoverInvalidatedSessionAsync(string message)
    {
        await Task.Yield();

        var accountId = _currentAccountId;
        var fallbackUsername = LoggedInUsername;
        if (!string.IsNullOrWhiteSpace(accountId))
        {
            try
            {
                var result = await _autoSignInUseCase.ExecuteAsync(accountId, CancellationToken.None);
                if (result.Success && result.Value.Success)
                {
                    _uiDispatcher.Invoke(() =>
                    {
                        if (!string.Equals(_currentAccountId, accountId, StringComparison.Ordinal))
                            return;

                        ClearError();
                        ApplySuccessfulLogin(result.Value, fallbackUsername);
                    });
                    return;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Session recovery sign-in failed; signing the user out");
            }
        }

        _uiDispatcher.Invoke(() =>
        {
            if (!string.Equals(_currentAccountId, accountId, StringComparison.Ordinal))
                return;

            _signOutUseCase.Execute();
            _heartbeatClient.Stop();
            _currentToken = null;
            _currentAccountId = null;
            _currentAccountNumericId = null;
            IsLoggedIn = false;
            LoggedInUsername = string.Empty;
            _linkedSecondAccount = null;
            SetError(GetDisplayErrorMessage(null, message));
        });
    }

    private static bool IsTransientHeartbeatFailure(string message)
    {
        return ShouldShowRetryLaterMessage(null, message);
    }

    private string RetryLaterErrorMessage => _localization["Error.TryAgainLater"];

    private string GetDisplayErrorMessage(string? code, string? message)
    {
        if (ShouldShowRetryLaterMessage(code, message))
            return RetryLaterErrorMessage;

        return message ?? _localization["Login.ConnectionError"];
    }

    private static bool ShouldShowRetryLaterMessage(string? code, string? message)
    {
        if (string.Equals(code, "Auth.HeartbeatFailed", StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.IsNullOrWhiteSpace(message))
            return false;

        var normalized = message.Trim().TrimEnd('.', '!', '?').ToLowerInvariant();
        return normalized is "lost connection to server" or
            "lost connection to the server" or
            "connection error" or
            "please logout and sign again" or
            "please logout and sign in again" or
            "please log out and sign again" or
            "please log out and sign in again";
    }

    partial void OnIsLoggedInChanged(bool value)
    {
        UpdatePlayButton();
        UpdateSecondAccountButton();
    }

    private async Task<bool> RefreshCurrentAccountSessionAsync()
    {
        var accountId = _currentAccountId;
        if (string.IsNullOrWhiteSpace(accountId))
            return false;

        try
        {
            var result = await _autoSignInUseCase.ExecuteAsync(accountId, CancellationToken.None);
            if (!result.Success || !result.Value.Success)
                return false;

            if (!string.Equals(_currentAccountId, accountId, StringComparison.Ordinal))
                return false;

            ApplySuccessfulLogin(result.Value, LoggedInUsername);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Refreshing the current account session failed");
            return false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoginAsync()
    {
        if (IsLoggingIn)
            return;

        if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(Password))
        {
            SetError(_localization["Login.InvalidCredentials"]);
            return;
        }

        ClearError();
        IsLoggingIn = true;
        OnPropertyChanged(nameof(LoginButtonText));
        await Task.Yield();

        try
        {
            var result = await _signInUseCase.ExecuteAsync(
                new SignInRequest(Username, Password, RememberMe, RememberMe));

            if (!result.Success)
            {
                SetError(LocalizeError(result.Error?.Code, result.Error?.Message));
                return;
            }

            Password = string.Empty;
            ApplySuccessfulLogin(result.Value, Username);
            await SyncLinkedSecondAccountAsync();
        }
        catch (Exception ex)
        {
            SetError(_localization["Login.ConnectionError"] + " " + ex.Message);
        }
        finally
        {
            IsLoggingIn = false;
            OnPropertyChanged(nameof(LoginButtonText));
        }
    }

    [RelayCommand]
    private void Logout()
    {
        _signOutUseCase.Execute();
        _heartbeatClient.Stop();
        _currentToken = null;
        _currentAccountId = null;
        _currentAccountNumericId = null;
        IsLoggedIn = false;
        LoggedInUsername = string.Empty;
        _linkedSecondAccount = null;
        Password = string.Empty;

        if (!RememberMe)
            Username = string.Empty;
    }

    public void ApplyAuthenticatedSession(
        string? token,
        string username,
        string? accountId = null,
        long? accountNumericId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
            return;

        _currentToken = token;
        _currentAccountId = accountId;
        _currentAccountNumericId = accountNumericId;
        IsLoggedIn = true;
        LoggedInUsername = username;
        _heartbeatClient.Start(token);
        UpdatePlayButton();
        UpdateSecondAccountButton();

        if (_isInitialized)
            _ = SyncLinkedSecondAccountAsync();
    }

    private void ApplySuccessfulLogin(AuthResult result, string fallbackUsername)
    {
        _currentToken = result.Token;
        _currentAccountId = result.AccountSlotId;
        _currentAccountNumericId = result.AccountId;
        IsLoggedIn = true;
        LoggedInUsername = result.AccountName ?? fallbackUsername;

        if (!string.IsNullOrWhiteSpace(result.Token))
            _heartbeatClient.Start(result.Token);

        UpdatePlayButton();
        UpdateSecondAccountButton();
    }

    private string LocalizeError(string? code, string? fallback)
    {
        return code switch
        {
            "Auth.InvalidCredentials" => _localization["Login.InvalidCredentials"],
            _ => fallback ?? _localization["Login.ConnectionError"]
        };
    }
}
