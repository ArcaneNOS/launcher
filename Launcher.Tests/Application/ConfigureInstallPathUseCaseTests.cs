using Launcher.Application.Settings;
using Launcher.Application.Abstractions;
using Launcher.Domain.Settings;

namespace Launcher.Tests.Application;

public sealed class ConfigureInstallPathUseCaseTests
{
    [Fact]
    public async Task ExecuteAsyncUpdatesInstallPathAndPreservesExistingSettings()
    {
        var repository = new FakeSettingsRepository(new LauncherSettings
        {
            InstallPath = @"C:\Arcane",
            LastUsername = "admin",
            AutoLoginEnabled = true,
            Language = "fr"
        });
        var useCase = new ConfigureInstallPathUseCase(repository);

        await useCase.ExecuteAsync(@"D:\Games\Arcane\", CancellationToken.None);

        Assert.Equal(@"D:\Games\Arcane", repository.SavedSettings?.InstallPath);
        Assert.Equal("admin", repository.SavedSettings?.LastUsername);
        Assert.True(repository.SavedSettings?.AutoLoginEnabled);
        Assert.Equal("fr", repository.SavedSettings?.Language);
    }

    [Fact]
    public void TryReadInstallPathArgumentSupportsSeparatedArgument()
    {
        var found = ConfigureInstallPathUseCase.TryReadInstallPathArgument(
            ["--configure-install-path", @"D:\Games\Arcane"],
            out var installPath);

        Assert.True(found);
        Assert.Equal(@"D:\Games\Arcane", installPath);
    }

    [Fact]
    public void TryReadInstallPathArgumentSupportsEqualsArgument()
    {
        var found = ConfigureInstallPathUseCase.TryReadInstallPathArgument(
            [@"--configure-install-path=D:\Games\Arcane"],
            out var installPath);

        Assert.True(found);
        Assert.Equal(@"D:\Games\Arcane", installPath);
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        private readonly LauncherSettings _settings;

        public FakeSettingsRepository(LauncherSettings settings)
        {
            _settings = settings;
        }

        public LauncherSettings? SavedSettings { get; private set; }

        public Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(_settings);
        }

        public Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken)
        {
            SavedSettings = settings;
            return Task.CompletedTask;
        }
    }
}
