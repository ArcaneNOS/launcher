using Launcher.Application.Abstractions;
using Launcher.Application.Game;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;

namespace Launcher.Tests.Application;

public sealed class GameUseCaseTests
{
    [Fact]
    public async Task PlayGameInstallsWhenGameIsNotInstalled()
    {
        var gameService = new FakeGameService(GameState.NotInstalled);
        var useCase = new PlayGameUseCase(gameService);

        var result = await useCase.ExecuteAsync(null, null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(gameService.InstallCalled);
    }

    private sealed class FakeGameService : IGameService
    {
        public FakeGameService(GameState state)
        {
            GameInfo.State = state;
        }

        public GameInfo GameInfo { get; } = new();
        public bool InstallCalled { get; private set; }
        public event EventHandler<GameState>? GameStateChanged;
        public Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task InstallGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            InstallCalled = true;
            return Task.CompletedTask;
        }
        public Task UpdateGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> VerifyIntegrityAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task RepairGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LaunchGameAsync(string? token = null, string? accountName = null) => Task.CompletedTask;
        public Task UninstallGameAsync() => Task.CompletedTask;
    }
}
