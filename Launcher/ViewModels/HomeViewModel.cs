using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Models;
using Launcher.Services.Interfaces;

namespace Launcher.ViewModels;

public partial class HomeViewModel : ViewModelBase
{
    private readonly IAuthService _authService;
    private readonly IDownloadService _downloadService;
    private readonly IGameService _gameService;
    private readonly IHeartbeatService _heartbeatService;
    private readonly ILocalizationService _localization;
    private readonly ISettingsService _settingsService;

    // Game state
    [ObservableProperty] private bool _canPlay;
    [ObservableProperty] private DownloadProgress? _downloadProgress;
    [ObservableProperty] private GameInfo _gameInfo = new();
    [ObservableProperty] private bool _isDownloading;

    private bool _isInitialized;
    [ObservableProperty] private bool _isLoggedIn;
    [ObservableProperty] private bool _isLoggingIn;
    [ObservableProperty] private bool _isVerifying;
    [ObservableProperty] private string _loggedInUsername = string.Empty;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _playButtonText = string.Empty;
    [ObservableProperty] private bool _rememberMe;

    // Login state
    [ObservableProperty] private string _username = string.Empty;

    public HomeViewModel(
        IGameService gameService,
        IDownloadService downloadService,
        ILocalizationService localization,
        ISettingsService settingsService,
        IAuthService authService,
        IHeartbeatService heartbeatService)
    {
        _gameService = gameService;
        _downloadService = downloadService;
        _localization = localization;
        _settingsService = settingsService;
        _authService = authService;
        _heartbeatService = heartbeatService;

        _gameService.GameStateChanged += OnGameStateChanged;
        _downloadService.ProgressChanged += OnProgressChanged;
        _localization.LanguageChanged += OnLanguageChanged;
        _heartbeatService.SessionInvalidated += OnSessionInvalidated;

        PlayButtonText = _localization["Home.Install"];
    }

    private void OnSessionInvalidated(object? sender, string message)
    {
        // Session was invalidated by server (e.g., logged in from another device)
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            _heartbeatService.Stop();
            _authService.Logout();
            IsLoggedIn = false;
            LoggedInUsername = string.Empty;
            SetError(message);
        });
    }

    public string LoginButtonText => IsLoggingIn
        ? _localization["Login.LoggingIn"]
        : _localization["Login.Login"];

    private void OnGameStateChanged(object? sender, GameState state)
    {
        GameInfo = _gameService.GameInfo;
        UpdatePlayButton();

        // Cache state for next startup (only stable states)
        if (state is GameState.Ready or GameState.NotInstalled or GameState.UpdateAvailable) SaveCachedState();
    }

    private void OnProgressChanged(object? sender, DownloadProgress progress)
    {
        DownloadProgress = progress;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        UpdatePlayButton();
        OnPropertyChanged(nameof(LoginButtonText));
    }

    private void UpdatePlayButton()
    {
        var baseCanPlay = GameInfo.State switch
        {
            GameState.NotInstalled => true,
            GameState.UpdateAvailable => true,
            GameState.Ready => true,
            GameState.Error => true,
            _ => false
        };

        PlayButtonText = GameInfo.State switch
        {
            GameState.NotInstalled => _localization["Home.Install"],
            GameState.UpdateAvailable => _localization["Home.Update"],
            GameState.Downloading => _localization["Home.Downloading"],
            GameState.Installing => _localization["Home.Installing"],
            GameState.Ready => _localization["Home.Play"],
            GameState.Running => _localization["Home.Running"],
            GameState.Repairing => _localization["Home.Repairing"],
            GameState.Error => _localization["Home.Repair"],
            _ => _localization["Home.Play"]
        };

        // Can only play if logged in (for Ready state) or can install/update without login
        CanPlay = baseCanPlay && (GameInfo.State != GameState.Ready || IsLoggedIn);

        IsDownloading = GameInfo.State is GameState.Downloading or GameState.Installing;
    }

    partial void OnIsLoggedInChanged(bool value)
    {
        UpdatePlayButton();
    }

    [RelayCommand]
    private async Task PlayAsync()
    {
        try
        {
            switch (GameInfo.State)
            {
                case GameState.NotInstalled:
                    await _gameService.InstallGameAsync(new Progress<DownloadProgress>(p => DownloadProgress = p));
                    break;

                case GameState.UpdateAvailable:
                    await _gameService.UpdateGameAsync(new Progress<DownloadProgress>(p => DownloadProgress = p));
                    break;

                case GameState.Ready:
                    // Ensure token is valid before launching (auto-refresh if expired)
                    if (!await _authService.EnsureValidTokenAsync())
                    {
                        SetError(_localization["Login.SessionExpired"]);
                        IsLoggedIn = false;
                        return;
                    }
                    await _gameService.LaunchGameAsync(_authService.CurrentToken, _authService.CurrentUsername);
                    break;

                case GameState.Error:
                    await _gameService.RepairGameAsync(new Progress<DownloadProgress>(p => DownloadProgress = p));
                    break;
            }
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
    }

    [RelayCommand]
    private async Task CancelDownloadAsync()
    {
        if (_downloadService.IsDownloading) await _downloadService.CancelDownloadAsync();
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

            // Save credentials if requested (always with auto-login enabled)
            if (RememberMe)
                _authService.SaveCredentials(Username, Password, true);
            else
                _authService.ClearCredentials();

            // Clear password from memory after login for security
            Password = string.Empty;

            IsLoggedIn = true;
            LoggedInUsername = result.AccountName ?? Username;

            // Start heartbeat to keep session alive
            if (!string.IsNullOrEmpty(result.Token))
                _heartbeatService.Start(result.Token);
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
        // Stop heartbeat first
        _heartbeatService.Stop();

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

    public async Task InitializeAsync()
    {
        // Skip if already initialized (singleton pattern)
        if (_isInitialized) return;
        _isInitialized = true;

        // 1. Load cached game state immediately (optimistic UI)
        var settings = _settingsService.Settings;
        GameInfo.State = settings.CachedGameState;
        GameInfo.InstalledVersion = settings.CachedInstalledVersion;
        GameInfo.InstallPath = settings.InstallPath;

        // 2. Reuse active session (from login window) or auto-login with saved credentials
        if (!string.IsNullOrWhiteSpace(_authService.CurrentToken) &&
            !_authService.IsTokenExpired())
        {
            IsLoggedIn = true;
            LoggedInUsername = _authService.CurrentUsername ?? settings.LastUsername ?? string.Empty;

            if (!string.IsNullOrEmpty(_authService.CurrentToken))
                _heartbeatService.Start(_authService.CurrentToken);
        }
        else if (_authService.HasSavedCredentials && _authService.IsAutoLoginEnabled)
        {
            var credentials = _authService.LoadCredentials();
            if (credentials.HasValue)
            {
                Username = credentials.Value.username;
                Password = credentials.Value.password;
                RememberMe = true;

                var result = await _authService.AuthenticateAsync(
                    credentials.Value.username,
                    credentials.Value.password);

                if (result.Success)
                {
                    IsLoggedIn = true;
                    LoggedInUsername = result.AccountName ?? credentials.Value.username;

                    // Start heartbeat after auto-login
                    if (!string.IsNullOrEmpty(result.Token))
                        _heartbeatService.Start(result.Token);
                }
                // If auth fails, user stays on login screen - no error shown
            }
        }

        UpdatePlayButton();

        // 3. Verify actual game state in background with delayed loading indicator
        using var delayCts = new CancellationTokenSource();
        _ = ShowDelayedVerifyingIndicator(delayCts.Token);

        try
        {
            await _gameService.CheckForUpdatesAsync();
        }
        finally
        {
            delayCts.Cancel();
            IsVerifying = false;
        }

        // 4. Update UI with verified state
        GameInfo = _gameService.GameInfo;
        UpdatePlayButton();

        // 5. Cache the verified state for next startup
        SaveCachedState();
    }

    private async Task ShowDelayedVerifyingIndicator(CancellationToken cancellationToken)
    {
        try
        {
            // Only show "Verifying..." if check takes > 200ms
            await Task.Delay(200, cancellationToken);
            IsVerifying = true;
        }
        catch (TaskCanceledException)
        {
            // Check completed before delay - no indicator needed
        }
    }

    private async void SaveCachedState()
    {
        var settings = _settingsService.Settings;
        settings.CachedGameState = GameInfo.State;
        settings.CachedInstalledVersion = GameInfo.InstalledVersion;
        await _settingsService.SaveAsync();
    }
}
