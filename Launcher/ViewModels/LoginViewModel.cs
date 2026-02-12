using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Services.Interfaces;

namespace Launcher.ViewModels;

public partial class LoginViewModel : ViewModelBase
{
    private readonly IAuthService _authService;
    private readonly ILocalizationService _localization;
    [ObservableProperty] private bool _autoLogin;
    [ObservableProperty] private bool _isLoggedIn;
    [ObservableProperty] private bool _isLoggingIn;
    [ObservableProperty] private string _loggedInUsername = string.Empty;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private bool _rememberMe;

    [ObservableProperty] private string _username = string.Empty;

    public LoginViewModel(IAuthService authService, ILocalizationService localization)
    {
        _authService = authService;
        _localization = localization;

        _localization.LanguageChanged += (_, _) => OnPropertyChanged(nameof(LoginButtonText));
    }

    public string LoginButtonText => IsLoggingIn
        ? _localization["Login.LoggingIn"]
        : _localization["Login.Login"];

    public async Task InitializeAsync()
    {
        if (!string.IsNullOrWhiteSpace(_authService.CurrentToken) &&
            !_authService.IsTokenExpired())
        {
            IsLoggedIn = true;
            LoggedInUsername = _authService.CurrentUsername ?? Username;
            return;
        }

        // Load saved credentials if available
        if (_authService.HasSavedCredentials)
        {
            var credentials = _authService.LoadCredentials();
            if (credentials.HasValue)
            {
                Username = credentials.Value.username;
                Password = credentials.Value.password;
                RememberMe = true;
                AutoLogin = _authService.IsAutoLoginEnabled;
            }
        }

        if (AutoLogin && !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(Password))
            await LoginCommand.ExecuteAsync(null);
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
            // Authenticate with the server
            var result = await _authService.AuthenticateAsync(Username, Password);

            if (!result.Success)
            {
                SetError(result.Error ?? _localization["Login.ConnectionError"]);
                return;
            }

            // Save credentials if requested
            if (RememberMe)
                _authService.SaveCredentials(Username, Password, AutoLogin);
            else
                _authService.ClearCredentials();

            IsLoggedIn = true;
            LoggedInUsername = result.AccountName ?? Username;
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
        _authService.Logout();
        IsLoggedIn = false;
        LoggedInUsername = string.Empty;
        Password = string.Empty;

        if (!RememberMe)
        {
            Username = string.Empty;
            _authService.ClearCredentials();
        }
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
