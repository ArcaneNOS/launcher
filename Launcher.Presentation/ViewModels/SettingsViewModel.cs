using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Application.Abstractions;
using Launcher.Application.Settings;
using Launcher.Domain.Game;
using Launcher.Domain.Settings;

namespace Launcher.Presentation.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private readonly IGameService _gameService;
    private readonly ILocalizationService _localization;
    private readonly ISaveSettingsUseCase _saveSettingsUseCase;
    private readonly ISettingsRepository _settingsRepository;
    private LauncherSettings _settings = new();

    [ObservableProperty] private bool _autoUpdate = true;
    [ObservableProperty] private string _currentVersion = "1.0.0";
    [ObservableProperty] private string _installedGameVersion = string.Empty;
    [ObservableProperty] private string _installPath = string.Empty;
    [ObservableProperty] private bool _isVerifying;
    [ObservableProperty] private bool _minimizeToTray = true;
    [ObservableProperty] private int _parallelDownloads = 4;
    [ObservableProperty] private GameLanguageInfo? _selectedGameLanguage;
    [ObservableProperty] private LauncherLanguageInfo? _selectedLanguage;
    [ObservableProperty] private LauncherTheme _selectedTheme = LauncherTheme.Dark;
    [ObservableProperty] private bool _showGameLanguageWarning;
    [ObservableProperty] private double _verifyProgress;
    [ObservableProperty] private string _verifyStatusText = string.Empty;

    private bool _isInitialized;

    public SettingsViewModel(
        ISettingsRepository settingsRepository,
        ISaveSettingsUseCase saveSettingsUseCase,
        IGameService gameService,
        ILocalizationService localization)
    {
        _settingsRepository = settingsRepository;
        _saveSettingsUseCase = saveSettingsUseCase;
        _gameService = gameService;
        _localization = localization;
        _gameService.GameStateChanged += OnGameStateChanged;

        AvailableLanguages = _localization.AvailableLanguages
            .Select(c => new LauncherLanguageInfo(c))
            .ToList();
    }

    public LauncherTheme[] AvailableThemes { get; } = Enum.GetValues<LauncherTheme>();

    public int[] AvailableParallelDownloads { get; } = [1, 2, 4, 8];

    public IReadOnlyList<LauncherLanguageInfo> AvailableLanguages { get; }

    public GameLanguageInfo[] AvailableGameLanguages => GameLanguageInfo.AvailableLanguages;

    public bool IsSettingsLocked => _gameService.GameInfo.State is GameState.Downloading or GameState.Installing;

    private bool CanUpdateSettings()
    {
        return !IsSettingsLocked;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _gameService.GameStateChanged -= OnGameStateChanged;

        base.Dispose(disposing);
    }

    private void OnGameStateChanged(object? sender, GameState state)
    {
        OnPropertyChanged(nameof(IsSettingsLocked));
        SaveSettingsCommand.NotifyCanExecuteChanged();
        BrowseInstallPathCommand.NotifyCanExecuteChanged();
    }

    public async Task InitializeAsync()
    {
        if (_isInitialized)
            return;

        _isInitialized = true;
        _settings = await _settingsRepository.LoadAsync(CancellationToken.None);

        InstallPath = _settings.InstallPath;
        SelectedTheme = _settings.Theme;
        AutoUpdate = _settings.AutoUpdate;
        MinimizeToTray = _settings.MinimizeToTray;
        ParallelDownloads = _settings.ParallelDownloads;

        var currentLangCode = _localization.CurrentCulture.TwoLetterISOLanguageName;
        SelectedLanguage = AvailableLanguages.FirstOrDefault(l =>
            l.Culture.TwoLetterISOLanguageName == currentLangCode) ?? AvailableLanguages[0];

        SelectedGameLanguage = AvailableGameLanguages.FirstOrDefault(l =>
            l.Code == _settings.GameLanguage) ?? AvailableGameLanguages[0];

        ShowGameLanguageWarning = _settings.GameLanguage != 0;

        RefreshLocalizedStrings();
    }

    private void RefreshLocalizedStrings()
    {
        var gameInfo = _gameService.GameInfo;
        InstalledGameVersion = string.IsNullOrEmpty(gameInfo.InstalledVersion)
            ? _localization["NotInstalled"]
            : gameInfo.InstalledVersion;
    }

    partial void OnSelectedThemeChanged(LauncherTheme value)
    {
        _settings.Theme = value;
    }

    partial void OnSelectedLanguageChanged(LauncherLanguageInfo? value)
    {
        if (value == null)
            return;

        _localization.SetLanguage(value.Culture.TwoLetterISOLanguageName);
        _settings.Language = value.Culture.TwoLetterISOLanguageName;
        RefreshLocalizedStrings();
    }

    partial void OnSelectedGameLanguageChanged(GameLanguageInfo? value)
    {
        if (value == null)
            return;

        _settings.GameLanguage = value.Code;
        ShowGameLanguageWarning = value.Code != 0;
    }

    partial void OnAutoUpdateChanged(bool value)
    {
        _settings.AutoUpdate = value;
    }

    partial void OnMinimizeToTrayChanged(bool value)
    {
        _settings.MinimizeToTray = value;
    }

    partial void OnParallelDownloadsChanged(int value)
    {
        _settings.ParallelDownloads = value;
    }

    partial void OnInstallPathChanged(string value)
    {
        _settings.InstallPath = value;
    }

    [RelayCommand(CanExecute = nameof(CanUpdateSettings))]
    private Task BrowseInstallPathAsync()
    {
        SetError(_localization["Settings.ChooseFolder"]);
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task VerifyGameFilesAsync()
    {
        IsLoading = true;
        IsVerifying = true;
        VerifyProgress = 0;
        VerifyStatusText = _localization["Settings.Verifying"];

        try
        {
            var isValid = await _gameService.VerifyIntegrityAsync(new Progress<double>(p =>
            {
                VerifyProgress = p;
                VerifyStatusText = $"{_localization["Settings.Verifying"]} {p:F0}%";
            }));

            if (!isValid)
            {
                VerifyStatusText = _localization["Settings.Repairing"];
                await _gameService.RepairGameAsync();
            }
            else
            {
                VerifyStatusText = _localization["Settings.VerifyComplete"];
            }
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
        finally
        {
            IsLoading = false;
            IsVerifying = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanUpdateSettings))]
    private async Task SaveSettingsAsync()
    {
        if (!CanUpdateSettings())
            return;

        var result = await _saveSettingsUseCase.ExecuteAsync(_settings);
        if (!result.Success && result.Error is not null)
            SetError(result.Error.Message);
    }
}
