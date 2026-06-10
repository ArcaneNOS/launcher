using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;

namespace Launcher.Presentation.ViewModels;

public partial class LoginViewModel : ViewModelBase
{
    private readonly ILocalizationService _localization;
    private readonly ILoadSavedCredentialsUseCase _loadSavedCredentialsUseCase;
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
        ILoadSavedCredentialsUseCase loadSavedCredentialsUseCase,
        ILocalizationService localization)
    {
        _signInUseCase = signInUseCase;
        _loadSavedCredentialsUseCase = loadSavedCredentialsUseCase;
        _localization = localization;

        _localization.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(LoginButtonText));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _localization.LanguageChanged -= OnLanguageChanged;

        base.Dispose(disposing);
    }

    public string LoginButtonText => IsLoggingIn
        ? _localization["Login.LoggingIn"]
        : _localization["Login.Login"];

    public string? CurrentAccountId { get; private set; }
    public long? CurrentAccountNumericId { get; private set; }
    public string? CurrentToken { get; private set; }
    public bool ForceRememberAccount { get; set; }

    public async Task InitializeAsync(bool suppressAutoLogin = false)
    {
        if (ForceRememberAccount)
        {
            RememberMe = true;
            AutoLogin = false;
            return;
        }

        var result = await _loadSavedCredentialsUseCase.ExecuteAsync();
        if (result.Success)
        {
            Username = result.Value.Credentials.Username;
            Password = result.Value.Credentials.Password;
            RememberMe = true;
            AutoLogin = result.Value.AutoLoginEnabled;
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

        try
        {
            var autoLogin = !ForceRememberAccount && RememberMe;
            var result = await _signInUseCase.ExecuteAsync(
                new SignInRequest(Username, Password, RememberMe, autoLogin, ForceRemember: ForceRememberAccount));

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
        CurrentAccountId = null;
        CurrentAccountNumericId = null;
        IsLoggedIn = false;
        LoggedInUsername = string.Empty;
        Password = string.Empty;

        if (!RememberMe)
            Username = string.Empty;
    }

    private void ApplySuccessfulLogin(AuthResult result, string fallbackUsername)
    {
        CurrentToken = result.Token;
        CurrentAccountId = result.AccountSlotId;
        CurrentAccountNumericId = result.AccountId;
        IsLoggedIn = true;
        LoggedInUsername = result.AccountName ?? fallbackUsername;
    }

    private string LocalizeError(string? code, string? fallback)
    {
        return code switch
        {
            "Auth.InvalidCredentials" => _localization["Login.InvalidCredentials"],
            "Auth.AccountBanned" => _localization["Login.AccountBanned"],
            "Auth.AccountInactive" => _localization["Login.AccountInactive"],
            "Auth.SessionCreateFailed" => _localization["Login.SessionCreateFailed"],
            "Auth.Unauthorized" => _localization["Login.Unauthorized"],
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
