using System.Globalization;
using Launcher.Application.Abstractions;
using Launcher.Application.Common;
using Launcher.Application.Settings;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;
using Launcher.Domain.Settings;
using Launcher.Presentation.ViewModels;

namespace Launcher.Tests.Presentation;

public sealed class SettingsViewModelTests
{
    [Theory]
    [InlineData(GameState.Downloading)]
    [InlineData(GameState.Installing)]
    [InlineData(GameState.Repairing)]
    public void SaveSettingsCommandIsDisabledWhileGameFileOperationIsActive(GameState state)
    {
        var viewModel = new SettingsViewModel(
            new FakeSettingsRepository(),
            new FakeSaveSettingsUseCase(),
            new FakeGameService(state),
            new FakeLocalizationService());

        Assert.False(viewModel.SaveSettingsCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(GameState.Downloading)]
    [InlineData(GameState.Installing)]
    [InlineData(GameState.Repairing)]
    public void VerifyGameFilesCommandIsDisabledWhileGameFileOperationIsActive(GameState state)
    {
        var viewModel = new SettingsViewModel(
            new FakeSettingsRepository(),
            new FakeSaveSettingsUseCase(),
            new FakeGameService(state),
            new FakeLocalizationService());

        Assert.False(viewModel.VerifyGameFilesCommand.CanExecute(null));
    }

    [Fact]
    public void SaveSettingsCommandCanExecuteUpdatesWhenGameStateChanges()
    {
        var gameService = new FakeGameService(GameState.Ready);
        var viewModel = new SettingsViewModel(
            new FakeSettingsRepository(),
            new FakeSaveSettingsUseCase(),
            gameService,
            new FakeLocalizationService());

        Assert.True(viewModel.SaveSettingsCommand.CanExecute(null));

        gameService.SetState(GameState.Downloading);

        Assert.False(viewModel.SaveSettingsCommand.CanExecute(null));
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        public Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(new LauncherSettings());
        }

        public Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSaveSettingsUseCase : ISaveSettingsUseCase
    {
        public Task<ApplicationResult<LauncherSettings>> ExecuteAsync(
            LauncherSettings settings,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ApplicationResult<LauncherSettings>.Ok(settings));
        }
    }

    private sealed class FakeGameService : IGameService
    {
        public FakeGameService(GameState state)
        {
            GameInfo.State = state;
        }

        public GameInfo GameInfo { get; } = new();
        public int RunningInstanceCount => 0;
        public int MaxRunningInstances => 2;
        public bool IsAccountRunning(string? accountId) => false;
        public event EventHandler<GameState>? GameStateChanged;

        public void SetState(GameState state)
        {
            GameInfo.State = state;
            GameStateChanged?.Invoke(this, state);
        }

        public Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task InstallGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> VerifyIntegrityAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task RepairGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LaunchGameAsync(string? token = null, string? accountName = null, string? accountId = null, long? accountNumericId = null) => Task.CompletedTask;
        public Task UninstallGameAsync() => Task.CompletedTask;
    }

    private sealed class FakeLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = new("en");
        public IReadOnlyList<CultureInfo> AvailableLanguages { get; } = [new("en")];
        public string this[string key] => GetString(key);
        public event EventHandler? LanguageChanged
        {
            add { }
            remove { }
        }

        public void SetLanguage(string cultureCode)
        {
            CurrentCulture = new CultureInfo(cultureCode);
        }

        public string GetString(string key)
        {
            return key;
        }

        public string GetString(string key, params object[] args)
        {
            return string.Format(GetString(key), args);
        }
    }
}
