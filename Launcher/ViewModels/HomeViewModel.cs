using System.Windows;
using System.Text;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Models;
using Launcher.Services.Interfaces;

namespace Launcher.ViewModels;

public partial class HomeViewModel : ViewModelBase
{
    private const string DefaultInstallPath = @"C:\Arcane";
    private readonly IAuthService _authService;
    private readonly IDownloadService _downloadService;
    private readonly IGameService _gameService;
    private readonly IHeartbeatService _heartbeatService;
    private readonly ILocalizationService _localization;
    private readonly INewsService _newsService;
    private readonly ISettingsService _settingsService;
    private readonly List<LatestNewsInfo> _latestNewsArticles = new();
    private readonly List<int> _thumbnailNewsIndices = new();
    private int _selectedNewsIndex = -1;

    // Game state
    [ObservableProperty] private bool _canPlay;
    [ObservableProperty] private DownloadProgress? _downloadProgress;
    [ObservableProperty] private GameInfo _gameInfo = new();
    [ObservableProperty] private bool _isDownloading;

    private bool _isInitialized;
    [ObservableProperty] private bool _isLoggedIn;
    [ObservableProperty] private bool _isLoggingIn;
    [ObservableProperty] private bool _isVerifying;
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

    // Login state
    [ObservableProperty] private string _username = string.Empty;

    public HomeViewModel(
        IGameService gameService,
        IDownloadService downloadService,
        ILocalizationService localization,
        INewsService newsService,
        ISettingsService settingsService,
        IAuthService authService,
        IHeartbeatService heartbeatService)
    {
        _gameService = gameService;
        _downloadService = downloadService;
        _localization = localization;
        _newsService = newsService;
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

    public double DisplayDownloadProgressPercentage => DownloadProgress is { TotalBytes: > 0 }
        ? DownloadProgress.ProgressPercentage
        : 0;

    public string DisplayDownloadPercent => DownloadProgress is { TotalBytes: > 0 }
        ? $"{DisplayDownloadProgressPercentage:0.0}%"
        : _localization["Common.None"];

    public string DisplayDownloadFileName
    {
        get
        {
            var raw = DownloadProgress?.FileName;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return _localization["Common.None"];
            }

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
        ? DownloadProgress.FormattedTotal
        : _localization["Common.None"];

    public string DisplayDownloadSpeed => DownloadProgress is { SpeedBytesPerSecond: > 0 }
        ? DownloadProgress.FormattedSpeed
        : _localization["Common.None"];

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

    partial void OnDownloadProgressChanged(DownloadProgress? value)
    {
        OnPropertyChanged(nameof(DisplayDownloadProgressPercentage));
        OnPropertyChanged(nameof(DisplayDownloadPercent));
        OnPropertyChanged(nameof(DisplayDownloadFileName));
        OnPropertyChanged(nameof(DisplayDownloadTotalSize));
        OnPropertyChanged(nameof(DisplayDownloadSpeed));
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        UpdatePlayButton();
        OnPropertyChanged(nameof(LoginButtonText));
        OnPropertyChanged(nameof(DisplayDownloadPercent));
        OnPropertyChanged(nameof(DisplayDownloadFileName));
        OnPropertyChanged(nameof(DisplayDownloadTotalSize));
        OnPropertyChanged(nameof(DisplayDownloadSpeed));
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
            if (GameInfo.State is GameState.NotInstalled or GameState.UpdateAvailable or GameState.Error)
            {
                await EnsureInstallPathForDownloadAsync();
            }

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

    private async Task EnsureInstallPathForDownloadAsync()
    {
        if (!string.IsNullOrWhiteSpace(_settingsService.Settings.InstallPath))
        {
            return;
        }

        _settingsService.SetInstallPath(DefaultInstallPath);
        GameInfo.InstallPath = DefaultInstallPath;
        await _settingsService.SaveAsync();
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
        await LoadLatestNewsAsync();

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

    private async Task LoadLatestNewsAsync()
    {
        var latestNews = await _newsService.GetLatestNewsAsync(4);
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
        {
            return;
        }

        var nextSelectedIndex = _thumbnailNewsIndices[thumbnailSlot];
        _thumbnailNewsIndices.RemoveAt(thumbnailSlot);

        if (_selectedNewsIndex >= 0 && _selectedNewsIndex < _latestNewsArticles.Count)
        {
            var previousMain = _latestNewsArticles[_selectedNewsIndex];
            if (!string.IsNullOrWhiteSpace(previousMain.Image))
            {
                // Keep UX stable: previous main always comes back on the right-most thumbnail slot.
                _thumbnailNewsIndices.Remove(_selectedNewsIndex);
                _thumbnailNewsIndices.Add(_selectedNewsIndex);
            }
        }

        _selectedNewsIndex = nextSelectedIndex;

        while (_thumbnailNewsIndices.Count > 3)
        {
            _thumbnailNewsIndices.RemoveAt(0);
        }

        RefreshNewsDisplay();
    }

    private void RefreshNewsDisplay()
    {
        if (_selectedNewsIndex < 0 || _selectedNewsIndex >= _latestNewsArticles.Count)
        {
            return;
        }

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
            {
                continue;
            }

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
            {
                outputLines.Add(lineBuilder.ToString());
            }
        }

        return string.Join(Environment.NewLine, outputLines);
    }
}
