using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;

namespace Launcher.Presentation.ViewModels;

public partial class LoginViewModel : ViewModelBase
{
    private readonly IAutoSignInUseCase _autoSignInUseCase;
    private readonly ILocalizationService _localization;
    private readonly ISignInUseCase _signInUseCase;

    [ObservableProperty] private bool _autoLogin;
    [ObservableProperty] private bool _isLoggedIn;
    [ObservableProperty] private bool _isLoggingIn;
    [ObservableProperty] private string _loggedInUsername = string.Empty;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private bool _rememberMe;
    [ObservableProperty] private string _username = string.Empty;

    public LoginViewModel(
        ISignInUseCase signInUseCase,
        IAutoSignInUseCase autoSignInUseCase,
        ILocalizationService localization)
    {
        _signInUseCase = signInUseCase;
        _autoSignInUseCase = autoSignInUseCase;
        _localization = localization;

        _localization.LanguageChanged += (_, _) => OnPropertyChanged(nameof(LoginButtonText));
    }

    public string LoginButtonText => IsLoggingIn
        ? _localization["Login.LoggingIn"]
        : _localization["Login.Login"];

    public string? CurrentToken { get; private set; }

    public Task InitializeAsync()
    {
        return AutoSignInAsync(showErrors: false);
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

        try
        {
            var result = await _signInUseCase.ExecuteAsync(
                new SignInRequest(Username, Password, RememberMe, AutoLogin));

            if (!result.Success)
            {
                SetError(LocalizeError(result.Error?.Code, result.Error?.Message));
                return;
            }

            ApplySuccessfulLogin(result.Value, Username);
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
        CurrentToken = null;
        IsLoggedIn = false;
        LoggedInUsername = string.Empty;
        Password = string.Empty;

        if (!RememberMe)
            Username = string.Empty;
    }

    private async Task AutoSignInAsync(bool showErrors)
    {
        if (IsLoggingIn)
            return;

        ClearError();
        IsLoggingIn = true;
        OnPropertyChanged(nameof(LoginButtonText));

        try
        {
            var result = await _autoSignInUseCase.ExecuteAsync();
            if (!result.Success)
            {
                if (showErrors)
                    SetError(LocalizeError(result.Error?.Code, result.Error?.Message));
                return;
            }

            ApplySuccessfulLogin(result.Value, result.Value.AccountName ?? Username);
            RememberMe = true;
            AutoLogin = true;
        }
        catch (Exception ex)
        {
            if (showErrors)
                SetError(_localization["Login.ConnectionError"] + " " + ex.Message);
        }
        finally
        {
            IsLoggingIn = false;
            OnPropertyChanged(nameof(LoginButtonText));
        }
    }

    private void ApplySuccessfulLogin(AuthResult result, string fallbackUsername)
    {
        CurrentToken = result.Token;
        IsLoggedIn = true;
        LoggedInUsername = result.AccountName ?? fallbackUsername;
    }

    private string LocalizeError(string? code, string? fallback)
    {
        return code switch
        {
            "Auth.InvalidCredentials" => _localization["Login.InvalidCredentials"],
            "Auth.AutoLoginDisabled" => fallback ?? _localization["Login.InvalidCredentials"],
            _ => fallback ?? _localization["Login.ConnectionError"]
        };
    }

    partial void OnRememberMeChanged(bool value)
    {
        if (!value) AutoLogin = false;
    }

    partial void OnAutoLoginChanged(bool value)
    {
        if (value) RememberMe = true;
    }
}
