using System.Globalization;
using Launcher.Application.Abstractions;
using Launcher.Application.Common;
using Launcher.Application.Updates;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;
using Launcher.Domain.Manifests;
using Launcher.Domain.Settings;
using Launcher.Presentation.ViewModels;

namespace Launcher.Tests.Presentation;

public sealed class MainViewModelTests
{
    [Fact]
    public async Task InitializeSkipsLauncherUpdateCheckWhenAutoUpdateIsDisabled()
    {
        var updateUseCase = new FakeCheckLauncherUpdateUseCase();
        var viewModel = new MainViewModel(
            new FakeGameService(),
            updateUseCase,
            new FakeLauncherUpdateService(),
            new FakeSettingsRepository(new LauncherSettings { AutoUpdate = false }),
            new FakeLocalizationService());

        await viewModel.InitializeCommand.ExecuteAsync(null);

        Assert.False(updateUseCase.ExecuteCalled);
        Assert.False(viewModel.IsLauncherUpdateAvailable);
    }

    [Theory]
    [InlineData(GameState.Downloading)]
    [InlineData(GameState.Installing)]
    [InlineData(GameState.Repairing)]
    public void CanOpenSettingsIsFalseWhileGameFileOperationIsActive(GameState state)
    {
        var viewModel = new MainViewModel(
            new FakeGameService(state),
            new FakeCheckLauncherUpdateUseCase(),
            new FakeLauncherUpdateService(),
            new FakeSettingsRepository(new LauncherSettings()),
            new FakeLocalizationService());

        Assert.False(viewModel.CanOpenSettings);
    }

    [Fact]
    public void CanOpenSettingsUpdatesWhenGameStateChanges()
    {
        var gameService = new FakeGameService(GameState.Ready);
        var viewModel = new MainViewModel(
            gameService,
            new FakeCheckLauncherUpdateUseCase(),
            new FakeLauncherUpdateService(),
            new FakeSettingsRepository(new LauncherSettings()),
            new FakeLocalizationService());
        var notifications = new List<string?>();
        viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

        gameService.SetState(GameState.Downloading);

        Assert.False(viewModel.CanOpenSettings);
        Assert.Contains(nameof(MainViewModel.CanOpenSettings), notifications);
    }

    private sealed class FakeGameService : IGameService
    {
        public FakeGameService(GameState state = GameState.NotInstalled)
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

    private sealed class FakeCheckLauncherUpdateUseCase : ICheckLauncherUpdateUseCase
    {
        public bool ExecuteCalled { get; private set; }

        public Task<ApplicationResult<bool>> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            ExecuteCalled = true;
            return Task.FromResult(ApplicationResult<bool>.Ok(true));
        }
    }

    private sealed class FakeLauncherUpdateService : ILauncherUpdateService
    {
        public string? CurrentVersion => "1.0.0";
        public string? LatestVersion => null;
        public bool IsUpdateAvailable => false;
        public event EventHandler<string>? UpdateAvailable
        {
            add { }
            remove { }
        }
        public event EventHandler? UpdateDownloaded
        {
            add { }
            remove { }
        }
        public Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task DownloadUpdateAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ApplyUpdateAndRestart()
        {
        }
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        private readonly LauncherSettings _settings;

        public FakeSettingsRepository(LauncherSettings settings)
        {
            _settings = settings;
        }

        public Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(_settings);
        }

        public Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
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
