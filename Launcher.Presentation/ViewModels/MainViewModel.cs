using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Application.Abstractions;
using Launcher.Application.Updates;
using Launcher.Domain.Game;

namespace Launcher.Presentation.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly IGameService _gameService;
    private readonly ICheckLauncherUpdateUseCase _checkLauncherUpdateUseCase;
    private readonly ILauncherUpdateService _launcherUpdateService;
    private readonly ILocalizationService _localization;
    private readonly ISettingsRepository _settingsRepository;

    [ObservableProperty] private GameInfo _gameInfo = new();
    [ObservableProperty] private bool _isLauncherUpdateAvailable;

    [ObservableProperty] private string _title = "Arcane Launcher";

    public bool CanOpenSettings =>
        GameInfo.State is not GameState.Downloading and not GameState.Installing and not GameState.Repairing;

    public MainViewModel(
        IGameService gameService,
        ICheckLauncherUpdateUseCase checkLauncherUpdateUseCase,
        ILauncherUpdateService launcherUpdateService,
        ISettingsRepository settingsRepository,
        ILocalizationService localization)
    {
        _gameService = gameService;
        _checkLauncherUpdateUseCase = checkLauncherUpdateUseCase;
        _launcherUpdateService = launcherUpdateService;
        _settingsRepository = settingsRepository;
        _localization = localization;

        _gameService.GameStateChanged += OnGameStateChanged;
        _launcherUpdateService.UpdateAvailable += OnLauncherUpdateAvailable;

        Title = _localization["AppTitle"];
        GameInfo = _gameService.GameInfo;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _gameService.GameStateChanged -= OnGameStateChanged;
            _launcherUpdateService.UpdateAvailable -= OnLauncherUpdateAvailable;
        }

        base.Dispose(disposing);
    }

    private void OnGameStateChanged(object? sender, GameState state)
    {
        GameInfo = _gameService.GameInfo;
        OnPropertyChanged(nameof(CanOpenSettings));
    }

    partial void OnGameInfoChanged(GameInfo value)
    {
        OnPropertyChanged(nameof(CanOpenSettings));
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

            if (settings.AutoUpdate)
            {
                var updateResult = await _checkLauncherUpdateUseCase.ExecuteAsync();
                if (updateResult.Success)
                    IsLauncherUpdateAvailable = updateResult.Value;
            }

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
