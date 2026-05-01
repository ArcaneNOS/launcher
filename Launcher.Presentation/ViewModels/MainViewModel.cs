using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Application.Abstractions;
using Launcher.Domain.Game;

namespace Launcher.Presentation.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly IGameService _gameService;
    private readonly ILauncherUpdateService _launcherUpdateService;
    private readonly ILocalizationService _localization;
    private readonly ISettingsRepository _settingsRepository;

    [ObservableProperty] private GameInfo _gameInfo = new();
    [ObservableProperty] private bool _isLauncherUpdateAvailable;
    [ObservableProperty] private string _title = "Arcane Launcher";

    public MainViewModel(
        IGameService gameService,
        ILauncherUpdateService launcherUpdateService,
        ISettingsRepository settingsRepository,
        ILocalizationService localization)
    {
        _gameService = gameService;
        _launcherUpdateService = launcherUpdateService;
        _settingsRepository = settingsRepository;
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
            var settings = await _settingsRepository.LoadAsync(CancellationToken.None);
            if (!string.IsNullOrEmpty(settings.Language))
                _localization.SetLanguage(settings.Language);

            IsLauncherUpdateAvailable = await _launcherUpdateService.CheckForUpdatesAsync();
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
    }
}
