using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Models;
using Launcher.Services.Interfaces;
using Wpf.Ui;

namespace Launcher.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly IGameService _gameService;
    private readonly ILauncherUpdateService _launcherUpdateService;
    private readonly ILocalizationService _localization;
    private readonly INavigationService _navigationService;
    private readonly ISettingsService _settingsService;

    [ObservableProperty] private GameInfo _gameInfo = new();

    [ObservableProperty] private bool _isLauncherUpdateAvailable;

    [ObservableProperty] private string _title = "MythicTale Launcher";

    public MainViewModel(
        IGameService gameService,
        ILauncherUpdateService launcherUpdateService,
        ISettingsService settingsService,
        INavigationService navigationService,
        ILocalizationService localization)
    {
        _gameService = gameService;
        _launcherUpdateService = launcherUpdateService;
        _settingsService = settingsService;
        _navigationService = navigationService;
        _localization = localization;

        _gameService.GameStateChanged += OnGameStateChanged;
        _launcherUpdateService.UpdateAvailable += OnLauncherUpdateAvailable;

        Title = _localization["AppTitle"];
    }

    private void OnGameStateChanged(object? sender, GameState state)
    {
        GameInfo = _gameService.GameInfo;
    }

    private void OnLauncherUpdateAvailable(object? sender, string version)
    {
        IsLauncherUpdateAvailable = true;
    }

    [RelayCommand]
    private async Task InitializeAsync()
    {
        IsLoading = true;
        try
        {
            await _settingsService.LoadAsync();

            // Apply saved language
            var savedLang = _settingsService.Settings.Language;
            if (!string.IsNullOrEmpty(savedLang)) _localization.SetLanguage(savedLang);

            await _launcherUpdateService.CheckForUpdatesAsync();
            await _gameService.CheckForUpdatesAsync();
            GameInfo = _gameService.GameInfo;
        }
        catch (Exception ex)
        {
            SetError(_localization.GetString("Error.Initialization", ex.Message));
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void NavigateTo(Type pageType)
    {
        _navigationService.Navigate(pageType);
    }
}