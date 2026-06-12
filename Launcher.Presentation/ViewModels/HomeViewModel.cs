using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Application.Common;
using Launcher.Application.Game;
using Launcher.Domain;
using Launcher.Domain.Accounts;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;
using Launcher.Domain.Settings;
using Launcher.Presentation.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Launcher.Presentation.ViewModels;

public partial class HomeViewModel : ViewModelBase
{
    private readonly IAutoSignInUseCase _autoSignInUseCase;
    private readonly IDownloadService _downloadService;
    private readonly IGameService _gameService;
    private readonly IHeartbeatClient _heartbeatClient;
    private readonly IInitializeHomeUseCase _initializeHomeUseCase;
    private readonly ILocalizationService _localization;
    private readonly IPlayGameUseCase _playGameUseCase;
    private readonly ICreateLinkedAccountUseCase _createLinkedAccountUseCase;
    private readonly ISettingsRepository _settingsRepository;
    private readonly ISignInUseCase _signInUseCase;
    private readonly ISignOutUseCase _signOutUseCase;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly IUserDialogService _userDialogService;
    private readonly ILogger<HomeViewModel> _logger;
    private LauncherSettings _settings = new();
    private string? _currentAccountId;
    private long? _currentAccountNumericId;
    private string? _currentToken;
    private LauncherAccountProfile? _linkedSecondAccount;
    private string? _activeGameErrorMessage;

    [ObservableProperty] private bool _canPlay;
    [ObservableProperty] private bool _canUseSecondAccount;
    [ObservableProperty] private DownloadProgress? _downloadProgress;
    [ObservableProperty] private GameInfo _gameInfo = new();
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private bool _isLoggedIn;
    [ObservableProperty] private bool _isLoggingIn;
    [ObservableProperty] private bool _isHomeReady;
    [ObservableProperty] private bool _isIntegrityChecking;
    [ObservableProperty] private bool _isSecondAccountBusy;
    [ObservableProperty] private bool _isVerifying;
    [ObservableProperty] private bool _showSecondAccountButton;
    [ObservableProperty] private string _loggedInUsername = string.Empty;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _playButtonText = string.Empty;
    [ObservableProperty] private bool _rememberMe;
    [ObservableProperty] private string _secondAccountButtonText = string.Empty;
    [ObservableProperty] private string _username = string.Empty;

    private bool _isInitialized;

    public HomeViewModel(
        IGameService gameService,
        IDownloadService downloadService,
        ILocalizationService localization,
        INewsService newsService,
        ISettingsRepository settingsRepository,
        ISignInUseCase signInUseCase,
        IAutoSignInUseCase autoSignInUseCase,
        ISignOutUseCase signOutUseCase,
        IHeartbeatClient heartbeatClient,
        IUiDispatcher uiDispatcher,
        IPlayGameUseCase playGameUseCase,
        ICreateLinkedAccountUseCase createLinkedAccountUseCase,
        IInitializeHomeUseCase initializeHomeUseCase,
        IUserDialogService? userDialogService = null,
        ILogger<HomeViewModel>? logger = null)
    {
        _gameService = gameService;
        _downloadService = downloadService;
        _localization = localization;
        _settingsRepository = settingsRepository;
        _signInUseCase = signInUseCase;
        _autoSignInUseCase = autoSignInUseCase;
        _signOutUseCase = signOutUseCase;
        _heartbeatClient = heartbeatClient;
        _uiDispatcher = uiDispatcher;
        _playGameUseCase = playGameUseCase;
        _createLinkedAccountUseCase = createLinkedAccountUseCase;
        _initializeHomeUseCase = initializeHomeUseCase;
        _userDialogService = userDialogService ?? NoopUserDialogService.Instance;
        _logger = logger ?? NullLogger<HomeViewModel>.Instance;
        News = new NewsViewModel(newsService, uiDispatcher, _logger);

        _gameService.GameStateChanged += OnGameStateChanged;
        _downloadService.ProgressChanged += OnProgressChanged;
        _localization.LanguageChanged += OnLanguageChanged;
        _heartbeatClient.SessionInvalidated += OnSessionInvalidated;

        PlayButtonText = _localization["Home.Install"];
        SecondAccountButtonText = _localization["Home.CreateSecondAccount"];
    }

    public NewsViewModel News { get; }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _gameService.GameStateChanged -= OnGameStateChanged;
            _downloadService.ProgressChanged -= OnProgressChanged;
            _localization.LanguageChanged -= OnLanguageChanged;
            _heartbeatClient.SessionInvalidated -= OnSessionInvalidated;
            News.Dispose();
        }

        base.Dispose(disposing);
    }

    public string LoginButtonText => IsLoggingIn
        ? _localization["Login.LoggingIn"]
        : _localization["Login.Login"];

    public double DisplayDownloadProgressPercentage => DownloadProgress is { TotalBytes: > 0 }
        ? Math.Max(DownloadProgress.ProgressPercentage, ShowDownloadProgress ? 2 : 0)
        : ShowDownloadProgress ? 2 : 0;

    public string DisplayDownloadPercent => DownloadProgress is { TotalBytes: > 0 }
        ? $"{ClampDisplayPercentage(DownloadProgress):0.0}%"
        : ShowDownloadProgress ? "0.0%" : _localization["Common.None"];

    /// <summary>
    ///     Never round an unfinished download up to 100.0% — with multi-GB totals the last
    ///     couple of megabytes already format as 100.0%, which reads as a hang.
    /// </summary>
    private static double ClampDisplayPercentage(DownloadProgress progress)
    {
        return progress.BytesDownloaded < progress.TotalBytes
            ? Math.Min(progress.ProgressPercentage, 99.9)
            : progress.ProgressPercentage;
    }

    public string DisplayDownloadFileName
    {
        get
        {
            if (DownloadProgress?.IsFinalizing == true)
                return _localization["Download.Finalizing"];

            var raw = DownloadProgress?.FileName;
            if (string.IsNullOrWhiteSpace(raw))
                return ShowDownloadProgress
                    ? _localization["Download.Calculating"]
                    : _localization["Common.None"];

            string fileName;
            try
            {
                var normalized = raw.Replace('\\', '/');
                fileName = Path.GetFileName(normalized);
            }
            catch (ArgumentException)
            {
                fileName = raw.Trim();
            }

            if (string.IsNullOrWhiteSpace(fileName))
                fileName = raw.Trim();

            return fileName.Length > 28 ? $"{fileName[..28]}..." : fileName;
        }
    }

    public string DisplayDownloadTotalSize => DownloadProgress is { TotalBytes: > 0 }
        ? DownloadProgress.FormattedRemaining
        : ShowDownloadProgress ? _localization["Download.Calculating"] : _localization["Common.None"];

    public string DisplayDownloadSpeed => DownloadProgress?.IsFinalizing == true
        ? _localization["Download.Finalizing"]
        : DownloadProgress is { SpeedBytesPerSecond: > 0 }
            ? DownloadProgress.FormattedSpeed
            : ShowDownloadProgress ? _localization["Download.Calculating"] : _localization["Common.None"];

    public bool ShowDownloadProgress => GameInfo.State is GameState.Downloading or GameState.Installing;

    partial void OnGameInfoChanged(GameInfo value)
    {
        NotifyDownloadDisplayChanged();
        UpdatePlayButton();
        UpdateSecondAccountButton();
        ApplyGameErrorMessage();
    }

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

    private void OnGameStateChanged(object? sender, GameState state)
    {
        _uiDispatcher.Invoke(() =>
        {
            var sameGameInfoInstance = ReferenceEquals(GameInfo, _gameService.GameInfo);
            GameInfo = _gameService.GameInfo;
            if (sameGameInfoInstance)
            {
                OnPropertyChanged(nameof(GameInfo));
                NotifyDownloadDisplayChanged();
            }

            UpdatePlayButton();
            UpdateSecondAccountButton();
            ApplyGameErrorMessage();

            if (state is GameState.Ready or GameState.NotInstalled or GameState.UpdateAvailable)
                SaveCachedState();
        });
    }

    private void OnProgressChanged(object? sender, DownloadProgress progress)
    {
        // Progress events arrive on download worker threads.
        _uiDispatcher.Invoke(() => DownloadProgress = progress);
    }

    partial void OnDownloadProgressChanged(DownloadProgress? value)
    {
        NotifyDownloadDisplayChanged();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        UpdatePlayButton();
        UpdateSecondAccountButton();
        OnPropertyChanged(nameof(LoginButtonText));
        NotifyDownloadDisplayChanged();
    }

    private void NotifyDownloadDisplayChanged()
    {
        OnPropertyChanged(nameof(ShowDownloadProgress));
        OnPropertyChanged(nameof(DisplayDownloadProgressPercentage));
        OnPropertyChanged(nameof(DisplayDownloadPercent));
        OnPropertyChanged(nameof(DisplayDownloadFileName));
        OnPropertyChanged(nameof(DisplayDownloadTotalSize));
        OnPropertyChanged(nameof(DisplayDownloadSpeed));
    }

    private void UpdatePlayButton()
    {
        var isCurrentAccountRunning = IsCurrentAccountRunning();
        var capacityAvailable = GameInfo.State != GameState.Running ||
                                _gameService.RunningInstanceCount < _gameService.MaxRunningInstances;

        PlayButtonText = GameInfo.State switch
        {
            GameState.NotInstalled => _localization["Home.Install"],
            GameState.UpdateAvailable => _localization["Home.Update"],
            GameState.Downloading => _localization["Home.Downloading"],
            GameState.Installing => _localization["Home.Installing"],
            GameState.Ready => _localization["Home.Play"],
            GameState.Running when isCurrentAccountRunning => _localization["Home.Running"],
            GameState.Running => _localization["Home.Play"],
            GameState.Repairing => _localization["Home.Repairing"],
            GameState.Error => _localization["Home.Repair"],
            _ => _localization["Home.Play"]
        };

        if (IsIntegrityChecking && GameInfo.State is GameState.Ready or GameState.Running)
            PlayButtonText = _localization["Settings.Verifying"];

        CanPlay = !IsIntegrityChecking && GameInfo.State switch
        {
            GameState.NotInstalled => true,
            GameState.UpdateAvailable => true,
            GameState.Ready => IsLoggedIn,
            GameState.Running => IsLoggedIn && capacityAvailable && !isCurrentAccountRunning,
            GameState.Error => true,
            _ => false
        };

        IsDownloading = GameInfo.State is GameState.Downloading or GameState.Installing;
    }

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

    private void ApplyGameErrorMessage()
    {
        if (GameInfo.State == GameState.Error &&
            !string.IsNullOrWhiteSpace(GameInfo.LastErrorMessage))
        {
            _activeGameErrorMessage = GameInfo.LastErrorMessage;
            SetError(GameInfo.LastErrorMessage);
            return;
        }

        if (_activeGameErrorMessage is not null &&
            string.Equals(ErrorMessage, _activeGameErrorMessage, StringComparison.Ordinal))
        {
            ClearError();
        }

        _activeGameErrorMessage = null;
    }

    private bool IsCurrentAccountRunning() =>
        !string.IsNullOrWhiteSpace(_currentAccountId) && _gameService.IsAccountRunning(_currentAccountId);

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

    partial void OnIsLoggedInChanged(bool value)
    {
        UpdatePlayButton();
        UpdateSecondAccountButton();
    }

    partial void OnIsSecondAccountBusyChanged(bool value)
    {
        UpdateSecondAccountButton();
    }

    [RelayCommand]
    private async Task PlayAsync()
    {
        if (!CanPlay)
        {
            UpdatePlayButton();
            UpdateSecondAccountButton();
            return;
        }

        try
        {
            if (GameInfo.State is GameState.NotInstalled or GameState.UpdateAvailable or GameState.Error)
                await EnsureInstallPathForDownloadAsync();

            var result = await _playGameUseCase.ExecuteAsync(
                _currentToken,
                LoggedInUsername,
                _currentAccountId,
                _currentAccountNumericId);
            if (!result.Success)
            {
                if (result.Error?.Code == "Auth.SessionExpired")
                {
                    _currentToken = null;
                    IsLoggedIn = false;
                    SetError(_localization["Login.SessionExpired"]);
                    return;
                }

                SetError(GetDisplayErrorMessage(result.Error?.Code, result.Error?.Message));
                return;
            }

            if (result.Value.RefreshedAuthentication is not null)
                ApplySuccessfulLogin(result.Value.RefreshedAuthentication, LoggedInUsername);

            GameInfo = result.Value.GameInfo;
            UpdatePlayButton();
            UpdateSecondAccountButton();
            if (GameInfo.State != GameState.Error)
                ClearError();
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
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

    [RelayCommand]
    private async Task CancelDownloadAsync()
    {
        if (_downloadService.IsDownloading)
            await _downloadService.CancelDownloadAsync();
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

    private async Task EnsureInstallPathForDownloadAsync()
    {
        var settings = await _settingsRepository.LoadAsync(CancellationToken.None);
        if (!string.IsNullOrWhiteSpace(settings.InstallPath))
        {
            _settings = settings;
            GameInfo.InstallPath = settings.InstallPath;
            return;
        }

        settings.InstallPath = ArcaneProduct.DefaultGameInstallPath;
        _settings = settings;
        GameInfo.InstallPath = ArcaneProduct.DefaultGameInstallPath;
        await _settingsRepository.SaveAsync(settings, CancellationToken.None);
    }

    private async Task AutoUpdateGameIfNeededAsync()
    {
        if (!_settings.AutoUpdate || GameInfo.State != GameState.UpdateAvailable)
            return;

        await EnsureInstallPathForDownloadAsync();
        var result = await _playGameUseCase.ExecuteAsync(cancellationToken: CancellationToken.None);
        if (!result.Success)
        {
            SetError(result.Error?.Message ?? _localization["Login.ConnectionError"]);
            return;
        }

        GameInfo = result.Value.GameInfo;
        UpdatePlayButton();
        UpdateSecondAccountButton();
        SaveCachedState();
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

    public async Task InitializeAsync()
    {
        if (_isInitialized)
        {
            News.Refresh();
            return;
        }

        _isInitialized = true;
        _settings = await _settingsRepository.LoadAsync(CancellationToken.None);
        RefreshLinkedSecondAccount();
        GameInfo.State = _settings.CachedGameState;
        GameInfo.InstalledVersion = _settings.CachedInstalledVersion;
        GameInfo.InstallPath = _settings.InstallPath;
        if (ShouldRunOneTimeIntegrityCheck())
            SetIntegrityCheckState(true);

        if (!IsLoggedIn && string.IsNullOrWhiteSpace(_currentToken) && _settings.AutoLoginEnabled)
        {
            var result = await _autoSignInUseCase.ExecuteAsync();
            if (result.Success)
            {
                RememberMe = true;
                ApplySuccessfulLogin(result.Value, result.Value.AccountName ?? _settings.LastUsername ?? string.Empty);
            }
        }

        await SyncLinkedSecondAccountAsync();
        UpdatePlayButton();
        UpdateSecondAccountButton();
        IsHomeReady = true;
        News.Refresh();

        using var delayCts = new CancellationTokenSource();
        _ = ShowDelayedVerifyingIndicator(delayCts.Token);

        try
        {
            var initializationResult = await _initializeHomeUseCase.ExecuteAsync();
            if (!initializationResult.Success)
            {
                if (IsIntegrityChecking)
                    SetIntegrityCheckState(false);
                SetError(initializationResult.Error?.Message ?? _localization["Error.Initialization"]);
                return;
            }

            GameInfo = initializationResult.Value;
        }
        finally
        {
            delayCts.Cancel();
            if (!IsIntegrityChecking)
                IsVerifying = false;
        }

        UpdatePlayButton();
        UpdateSecondAccountButton();
        SaveCachedState();
        await AutoUpdateGameIfNeededAsync();
        await RunOneTimeIntegrityCheckAsync();
    }

    private const int CurrentIntegrityGeneration = 1;

    /// <summary>
    ///     One-time content sweep of the installed files, tracked per integrity generation.
    ///     Launchers before the chunk-verification fix could complete a download yet leave a
    ///     right-size/wrong-content file on disk, which crashes the game client at login
    ///     (EOutOfMemory). The play buttons stay disabled until the sweep finishes so a corrupt
    ///     install cannot be launched mid-check. Bump <see cref="CurrentIntegrityGeneration"/>
    ///     to force a new sweep for every install.
    /// </summary>
    private async Task RunOneTimeIntegrityCheckAsync()
    {
        if (!ShouldRunOneTimeIntegrityCheck())
        {
            if (IsIntegrityChecking)
                SetIntegrityCheckState(false);
            return;
        }

        SetIntegrityCheckState(true);
        try
        {
            var verifyingLabel = _localization["Settings.Verifying"];
            var isValid = await _gameService.VerifyIntegrityAsync(new Progress<double>(p =>
                PlayButtonText = $"{verifyingLabel} {p:F0}%"));

            if (!isValid)
                await _gameService.RepairGameAsync();

            if (GameInfo.State == GameState.Error)
                return; // repair failed; leave the generation unmarked so the sweep reruns next start

            var settings = await _settingsRepository.LoadAsync(CancellationToken.None);
            settings.VerifiedIntegrityGeneration = CurrentIntegrityGeneration;
            await _settingsRepository.SaveAsync(settings, CancellationToken.None);
            _settings = settings;
        }
        catch (Exception ex)
        {
            // The sweep itself failing (e.g. CDN hiccup) must never lock the player out;
            // the generation stays unmarked so the check reruns on the next launcher start.
            SetError(ex.Message);
        }
        finally
        {
            SetIntegrityCheckState(false);
        }
    }

    private bool ShouldRunOneTimeIntegrityCheck()
    {
        return _settings.VerifiedIntegrityGeneration < CurrentIntegrityGeneration &&
               _settings.GameUpdatesEnabled &&
               GameInfo.State == GameState.Ready;
    }

    private void SetIntegrityCheckState(bool isChecking)
    {
        IsIntegrityChecking = isChecking;
        IsVerifying = isChecking;
        UpdatePlayButton();
        UpdateSecondAccountButton();
    }

    private async Task ShowDelayedVerifyingIndicator(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(200, cancellationToken);
            IsVerifying = true;
        }
        catch (TaskCanceledException)
        {
        }
    }

    private void SaveCachedState()
    {
        _ = SaveCachedStateAsync();
    }

    private async Task SaveCachedStateAsync()
    {
        var settings = await _settingsRepository.LoadAsync(CancellationToken.None);
        settings.CachedGameState = GameInfo.State;
        settings.CachedInstalledVersion = GameInfo.InstalledVersion;
        await _settingsRepository.SaveAsync(settings, CancellationToken.None);
        _settings = settings;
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

    private string LocalizeError(string? code, string? fallback)
    {
        return code switch
        {
            "Auth.InvalidCredentials" => _localization["Login.InvalidCredentials"],
            _ => fallback ?? _localization["Login.ConnectionError"]
        };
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

    private sealed class NoopUserDialogService : IUserDialogService
    {
        public static readonly NoopUserDialogService Instance = new();

        private NoopUserDialogService()
        {
        }

        public void ShowInformation(string title, string message)
        {
        }

        public void ShowWarning(string title, string message)
        {
        }

        public string? PromptText(string title, string message, string initialValue) => null;
    }
}
