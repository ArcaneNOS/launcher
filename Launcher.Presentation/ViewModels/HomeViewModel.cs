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
using Launcher.Domain.News;
using Launcher.Domain.Settings;
using Launcher.Presentation.Abstractions;

namespace Launcher.Presentation.ViewModels;

public partial class HomeViewModel : ViewModelBase
{
    private readonly IAutoSignInUseCase _autoSignInUseCase;
    private readonly IDownloadService _downloadService;
    private readonly IGameService _gameService;
    private readonly IHeartbeatClient _heartbeatClient;
    private readonly IInitializeHomeUseCase _initializeHomeUseCase;
    private readonly ILocalizationService _localization;
    private readonly INewsService _newsService;
    private readonly IPlayGameUseCase _playGameUseCase;
    private readonly ICreateLinkedAccountUseCase _createLinkedAccountUseCase;
    private readonly ISettingsRepository _settingsRepository;
    private readonly ISignInUseCase _signInUseCase;
    private readonly ISignOutUseCase _signOutUseCase;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly IUserDialogService _userDialogService;
    private readonly List<LatestNewsInfo> _latestNewsArticles = new();
    private readonly List<int> _thumbnailNewsIndices = new();
    private LauncherSettings _settings = new();
    private string? _currentAccountId;
    private long? _currentAccountNumericId;
    private string? _currentToken;
    private LauncherAccountProfile? _linkedSecondAccount;
    private string? _activeGameErrorMessage;
    private int _selectedNewsIndex = -1;

    [ObservableProperty] private bool _canPlay;
    [ObservableProperty] private bool _canUseSecondAccount;
    [ObservableProperty] private DownloadProgress? _downloadProgress;
    [ObservableProperty] private GameInfo _gameInfo = new();
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private bool _isLoggedIn;
    [ObservableProperty] private bool _isLoggingIn;
    [ObservableProperty] private bool _isNewsLoading;
    [ObservableProperty] private bool _isHomeReady;
    [ObservableProperty] private bool _isSecondAccountBusy;
    [ObservableProperty] private bool _isVerifying;
    [ObservableProperty] private bool _showSecondAccountButton;
    [ObservableProperty] private string _latestNewsSummary = string.Empty;
    [ObservableProperty] private string _latestNewsText = string.Empty;
    [ObservableProperty] private string _latestNewsTitle = string.Empty;
    [ObservableProperty] private string _latestNewsImageUrl = string.Empty;
    [ObservableProperty] private string _latestNewsThumbnail1Url = string.Empty;
    [ObservableProperty] private int _latestNewsThumbnail1Index = -1;
    [ObservableProperty] private string _latestNewsThumbnail2Url = string.Empty;
    [ObservableProperty] private int _latestNewsThumbnail2Index = -1;
    [ObservableProperty] private string _latestNewsThumbnail3Url = string.Empty;
    [ObservableProperty] private int _latestNewsThumbnail3Index = -1;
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
        IUserDialogService? userDialogService = null)
    {
        _gameService = gameService;
        _downloadService = downloadService;
        _localization = localization;
        _newsService = newsService;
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

        _gameService.GameStateChanged += OnGameStateChanged;
        _downloadService.ProgressChanged += OnProgressChanged;
        _localization.LanguageChanged += OnLanguageChanged;
        _heartbeatClient.SessionInvalidated += OnSessionInvalidated;

        PlayButtonText = _localization["Home.Install"];
        SecondAccountButtonText = _localization["Home.CreateSecondAccount"];
    }

    public string LoginButtonText => IsLoggingIn
        ? _localization["Login.LoggingIn"]
        : _localization["Login.Login"];

    public double DisplayDownloadProgressPercentage => DownloadProgress is { TotalBytes: > 0 }
        ? Math.Max(DownloadProgress.ProgressPercentage, ShowDownloadProgress ? 2 : 0)
        : ShowDownloadProgress ? 2 : 0;

    public string DisplayDownloadPercent => DownloadProgress is { TotalBytes: > 0 }
        ? $"{DownloadProgress.ProgressPercentage:0.0}%"
        : ShowDownloadProgress ? "0.0%" : _localization["Common.None"];

    public string DisplayDownloadFileName
    {
        get
        {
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

    public string DisplayDownloadSpeed => DownloadProgress is { SpeedBytesPerSecond: > 0 }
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
            catch
            {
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
        DownloadProgress = progress;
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

        CanPlay = GameInfo.State switch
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
        CanUseSecondAccount = IsLoggedIn &&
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
        catch
        {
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
            RefreshLatestNewsInBackground();
            return;
        }

        _isInitialized = true;
        _settings = await _settingsRepository.LoadAsync(CancellationToken.None);
        RefreshLinkedSecondAccount();
        GameInfo.State = _settings.CachedGameState;
        GameInfo.InstalledVersion = _settings.CachedInstalledVersion;
        GameInfo.InstallPath = _settings.InstallPath;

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
        RefreshLatestNewsInBackground();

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
            IsVerifying = false;
        }

        UpdatePlayButton();
        UpdateSecondAccountButton();
        SaveCachedState();
        await AutoUpdateGameIfNeededAsync();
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

    private void RefreshLatestNewsInBackground()
    {
        IsNewsLoading = true;
        _ = LoadLatestNewsAsync();
    }

    private async Task LoadLatestNewsAsync()
    {
        IReadOnlyList<LatestNewsInfo> latestNews;
        try
        {
            latestNews = await _newsService.GetLatestNewsAsync(4);
        }
        catch
        {
            latestNews = Array.Empty<LatestNewsInfo>();
        }

        _uiDispatcher.Invoke(() =>
        {
            ApplyLatestNews(latestNews);
            IsHomeReady = true;
            IsNewsLoading = false;
        });
    }

    private void ApplyLatestNews(IReadOnlyList<LatestNewsInfo> latestNews)
    {
        _latestNewsArticles.Clear();
        _latestNewsArticles.AddRange(latestNews);
        _thumbnailNewsIndices.Clear();

        if (_latestNewsArticles.Count == 0)
        {
            LatestNewsTitle = string.Empty;
            LatestNewsSummary = string.Empty;
            LatestNewsText = string.Empty;
            LatestNewsImageUrl = string.Empty;
            LatestNewsThumbnail1Url = string.Empty;
            LatestNewsThumbnail1Index = -1;
            LatestNewsThumbnail2Url = string.Empty;
            LatestNewsThumbnail2Index = -1;
            LatestNewsThumbnail3Url = string.Empty;
            LatestNewsThumbnail3Index = -1;
            _selectedNewsIndex = -1;
            return;
        }

        _selectedNewsIndex = 0;
        _thumbnailNewsIndices.AddRange(
            _latestNewsArticles
                .Select((news, index) => new { news, index })
                .Where(x => x.index != _selectedNewsIndex && !string.IsNullOrWhiteSpace(x.news.Image))
                .Select(x => x.index)
                .Take(3));

        RefreshNewsDisplay();
    }

    [RelayCommand]
    private void SelectNews(object? thumbnailSlotParameter)
    {
        var thumbnailSlot = thumbnailSlotParameter switch
        {
            int i => i,
            string s when int.TryParse(s, out var parsed) => parsed,
            _ => -1
        };

        if (thumbnailSlot < 0 || thumbnailSlot >= _thumbnailNewsIndices.Count || _selectedNewsIndex < 0)
            return;

        var nextSelectedIndex = _thumbnailNewsIndices[thumbnailSlot];
        _thumbnailNewsIndices.RemoveAt(thumbnailSlot);

        if (_selectedNewsIndex >= 0 && _selectedNewsIndex < _latestNewsArticles.Count)
        {
            var previousMain = _latestNewsArticles[_selectedNewsIndex];
            if (!string.IsNullOrWhiteSpace(previousMain.Image))
            {
                _thumbnailNewsIndices.Remove(_selectedNewsIndex);
                _thumbnailNewsIndices.Add(_selectedNewsIndex);
            }
        }

        _selectedNewsIndex = nextSelectedIndex;

        while (_thumbnailNewsIndices.Count > 3)
            _thumbnailNewsIndices.RemoveAt(0);

        RefreshNewsDisplay();
    }

    private void RefreshNewsDisplay()
    {
        if (_selectedNewsIndex < 0 || _selectedNewsIndex >= _latestNewsArticles.Count)
            return;

        var selectedNews = _latestNewsArticles[_selectedNewsIndex];
        LatestNewsTitle = selectedNews.Title;
        LatestNewsSummary = selectedNews.Summary;
        LatestNewsText = FormatNewsBody(selectedNews.Text);
        LatestNewsImageUrl = selectedNews.Image;

        LatestNewsThumbnail1Index = _thumbnailNewsIndices.Count > 0 ? _thumbnailNewsIndices[0] : -1;
        LatestNewsThumbnail2Index = _thumbnailNewsIndices.Count > 1 ? _thumbnailNewsIndices[1] : -1;
        LatestNewsThumbnail3Index = _thumbnailNewsIndices.Count > 2 ? _thumbnailNewsIndices[2] : -1;

        LatestNewsThumbnail1Url = LatestNewsThumbnail1Index >= 0 && LatestNewsThumbnail1Index < _latestNewsArticles.Count
            ? _latestNewsArticles[LatestNewsThumbnail1Index].Image
            : string.Empty;
        LatestNewsThumbnail2Url = LatestNewsThumbnail2Index >= 0 && LatestNewsThumbnail2Index < _latestNewsArticles.Count
            ? _latestNewsArticles[LatestNewsThumbnail2Index].Image
            : string.Empty;
        LatestNewsThumbnail3Url = LatestNewsThumbnail3Index >= 0 && LatestNewsThumbnail3Index < _latestNewsArticles.Count
            ? _latestNewsArticles[LatestNewsThumbnail3Index].Image
            : string.Empty;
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
        catch
        {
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

    private static string FormatNewsBody(string value, int maxCharsPerLine = 78)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var outputLines = new List<string>();
        var paragraphs = value.Replace("\r\n", "\n").Split('\n');

        foreach (var paragraphRaw in paragraphs)
        {
            var normalizedParagraph = string.Join(' ', paragraphRaw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (string.IsNullOrWhiteSpace(normalizedParagraph))
                continue;

            var lineBuilder = new StringBuilder();
            var words = normalizedParagraph.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var word in words)
            {
                if (lineBuilder.Length == 0)
                {
                    lineBuilder.Append(word);
                    continue;
                }

                if (lineBuilder.Length + 1 + word.Length <= maxCharsPerLine)
                {
                    lineBuilder.Append(' ').Append(word);
                    continue;
                }

                outputLines.Add(lineBuilder.ToString());
                lineBuilder.Clear();
                lineBuilder.Append(word);
            }

            if (lineBuilder.Length > 0)
                outputLines.Add(lineBuilder.ToString());
        }

        return string.Join(Environment.NewLine, outputLines);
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
