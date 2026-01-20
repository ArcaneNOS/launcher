using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Models;
using Launcher.Services.Interfaces;
using Microsoft.Win32;
using Wpf.Ui.Appearance;

namespace Launcher.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private readonly IGameService _gameService;
    private readonly ILocalizationService _localization;
    private readonly ISettingsService _settingsService;

    [ObservableProperty] private bool _autoUpdate = true;

    [ObservableProperty] private string _currentVersion = "1.0.0";

    [ObservableProperty] private string _installedGameVersion = string.Empty;

    [ObservableProperty] private string _installPath = string.Empty;

    private bool _isInitialized;

    [ObservableProperty] private bool _isVerifying;

    [ObservableProperty] private bool _minimizeToTray = true;

    [ObservableProperty] private int _parallelDownloads = 4;

    [ObservableProperty] private GameLanguageInfo? _selectedGameLanguage;

    [ObservableProperty] private LauncherLanguageInfo? _selectedLanguage;

    [ObservableProperty] private LauncherTheme _selectedTheme = LauncherTheme.Dark;

    [ObservableProperty] private bool _showGameLanguageWarning;

    [ObservableProperty] private double _verifyProgress;

    [ObservableProperty] private string _verifyStatusText = string.Empty;

    public SettingsViewModel(
        ISettingsService settingsService,
        IGameService gameService,
        ILocalizationService localization)
    {
        _settingsService = settingsService;
        _gameService = gameService;
        _localization = localization;

        // Build launcher language list with proper capitalization
        AvailableLanguages = _localization.AvailableLanguages
            .Select(c => new LauncherLanguageInfo(c))
            .ToList();
    }

    public LauncherTheme[] AvailableThemes { get; } = Enum.GetValues<LauncherTheme>();

    public int[] AvailableParallelDownloads { get; } = [1, 2, 4, 8];

    public IReadOnlyList<LauncherLanguageInfo> AvailableLanguages { get; }

    public GameLanguageInfo[] AvailableGameLanguages => GameLanguageInfo.AvailableLanguages;

    public void Initialize()
    {
        // Skip if already initialized (singleton pattern)
        if (_isInitialized) return;
        _isInitialized = true;

        var settings = _settingsService.Settings;
        InstallPath = settings.InstallPath;
        SelectedTheme = settings.Theme;
        AutoUpdate = settings.AutoUpdate;
        MinimizeToTray = settings.MinimizeToTray;
        ParallelDownloads = settings.ParallelDownloads;

        // Find the matching launcher language
        var currentLangCode = _localization.CurrentCulture.TwoLetterISOLanguageName;
        SelectedLanguage = AvailableLanguages.FirstOrDefault(l =>
            l.Culture.TwoLetterISOLanguageName == currentLangCode) ?? AvailableLanguages[0];

        // Find the matching game language
        SelectedGameLanguage = AvailableGameLanguages.FirstOrDefault(l =>
            l.Code == settings.GameLanguage) ?? AvailableGameLanguages[0];

        // Show warning if non-English language is selected
        ShowGameLanguageWarning = settings.GameLanguage != 0;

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
        _settingsService.SetTheme(value);

        var theme = value switch
        {
            LauncherTheme.Light => ApplicationTheme.Light,
            LauncherTheme.Dark => ApplicationTheme.Dark,
            _ => ApplicationTheme.Unknown
        };

        if (theme != ApplicationTheme.Unknown) ApplicationThemeManager.Apply(theme);
    }

    partial void OnSelectedLanguageChanged(LauncherLanguageInfo? value)
    {
        if (value == null) return;

        _localization.SetLanguage(value.Culture.TwoLetterISOLanguageName);
        _settingsService.Settings.Language = value.Culture.TwoLetterISOLanguageName;

        RefreshLocalizedStrings();
    }

    partial void OnSelectedGameLanguageChanged(GameLanguageInfo? value)
    {
        if (value == null) return;

        _settingsService.SetGameLanguage(value.Code);

        // Show warning if non-English language is selected
        ShowGameLanguageWarning = value.Code != 0;
    }

    partial void OnAutoUpdateChanged(bool value)
    {
        _settingsService.SetAutoUpdate(value);
    }

    partial void OnMinimizeToTrayChanged(bool value)
    {
        _settingsService.SetMinimizeToTray(value);
    }

    partial void OnParallelDownloadsChanged(int value)
    {
        _settingsService.SetParallelDownloads(value);
    }

    [RelayCommand]
    private async Task BrowseInstallPathAsync()
    {
        var dialog = new OpenFolderDialog
        {
            Title = _localization["Settings.ChooseFolder"]
        };

        if (dialog.ShowDialog() == true)
        {
            InstallPath = dialog.FolderName;
            _settingsService.SetInstallPath(InstallPath);
            await _settingsService.SaveAsync();
        }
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
                // Files are corrupted/missing - automatically repair them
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

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        await _settingsService.SaveAsync();
    }
}