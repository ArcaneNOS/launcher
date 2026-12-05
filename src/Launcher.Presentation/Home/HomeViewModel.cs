using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Application.Game;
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
    private bool _downloadProgressWasVisibleForCurrentOperation;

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

    partial void OnGameInfoChanged(GameInfo value)
    {
        TrackDownloadProgressVisibility(value.State);
        NotifyDownloadDisplayChanged();
        UpdatePlayButton();
        UpdateSecondAccountButton();
        ApplyGameErrorMessage();
    }

    private void OnGameStateChanged(object? sender, GameState state)
    {
        _uiDispatcher.Invoke(() =>
        {
            var sameGameInfoInstance = ReferenceEquals(GameInfo, _gameService.GameInfo);
            GameInfo = _gameService.GameInfo;
            TrackDownloadProgressVisibility(state);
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

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        UpdatePlayButton();
        UpdateSecondAccountButton();
        OnPropertyChanged(nameof(LoginButtonText));
        NotifyDownloadDisplayChanged();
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
        if (HasLiveGameFileOperation())
        {
            var liveGameInfo = _gameService.GameInfo;
            if (string.IsNullOrWhiteSpace(liveGameInfo.InstalledVersion))
                liveGameInfo.InstalledVersion = _settings.CachedInstalledVersion;
            if (string.IsNullOrWhiteSpace(liveGameInfo.InstallPath))
                liveGameInfo.InstallPath = _settings.InstallPath;

            GameInfo = liveGameInfo;
        }
        else
        {
            GameInfo.State = _settings.CachedGameState;
            GameInfo.InstalledVersion = _settings.CachedInstalledVersion;
            GameInfo.InstallPath = _settings.InstallPath;
        }

        if (!IsLoggedIn && string.IsNullOrWhiteSpace(_currentToken) && _settings.AutoLoginEnabled)
        {
            var result = await _autoSignInUseCase.ExecuteAsync();
            if (result.Success)
            {
                RememberMe = true;
                ApplySuccessfulLogin(result.Value, result.Value.AccountName ?? _settings.LastUsername ?? string.Empty);
            }
        }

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
        _ = SyncLinkedSecondAccountAsync();
    }

    private void SaveCachedState()
    {
        _ = SaveCachedStateAsync();
    }

    private async Task SaveCachedStateAsync()
    {
        // Only stable states belong in the cache. Persisting a transient one (Downloading/
        // Installing/Repairing) would strand the next launch on a fake "busy" screen with no
        // download actually running. This mirrors the filter in OnGameStateChanged.
        if (GameInfo.State is not (GameState.Ready or GameState.NotInstalled or GameState.UpdateAvailable))
            return;

        var settings = await _settingsRepository.LoadAsync(CancellationToken.None);
        settings.CachedGameState = GameInfo.State;
        settings.CachedInstalledVersion = GameInfo.InstalledVersion;
        await _settingsRepository.SaveAsync(settings, CancellationToken.None);
        _settings = settings;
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
