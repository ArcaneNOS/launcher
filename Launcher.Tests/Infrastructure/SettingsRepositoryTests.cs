using System.Text.Json;
using Launcher.Domain.Game;
using Launcher.Domain.Settings;
using Launcher.Infrastructure.Settings;

namespace Launcher.Tests.Infrastructure;

public sealed class SettingsRepositoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ArcaneSettingsTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task LoadReadsLegacySettingsWhenArcaneSettingsDoNotExist()
    {
        var paths = new FakeAppDataPathProvider(_root);
        Directory.CreateDirectory(paths.LegacyLauncherFolder);
        await File.WriteAllTextAsync(
            Path.Combine(paths.LegacyLauncherFolder, "settings.json"),
            JsonSerializer.Serialize(new LauncherSettings
            {
                LastUsername = "legacy-user",
                CachedGameState = GameState.Ready
            }));

        var repository = new SettingsRepository(paths);

        var settings = await repository.LoadAsync(CancellationToken.None);

        Assert.Equal("legacy-user", settings.LastUsername);
        Assert.Equal(GameState.Ready, settings.CachedGameState);
    }

    [Fact]
    public async Task SaveWritesArcaneSettingsPath()
    {
        var paths = new FakeAppDataPathProvider(_root);
        var repository = new SettingsRepository(paths);

        await repository.SaveAsync(new LauncherSettings { LastUsername = "arcane-user" }, CancellationToken.None);

        var settingsPath = Path.Combine(paths.ArcaneLauncherFolder, "settings.json");
        Assert.True(File.Exists(settingsPath));
        Assert.Contains("arcane-user", await File.ReadAllTextAsync(settingsPath));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private sealed class FakeAppDataPathProvider : IAppDataPathProvider
    {
        public FakeAppDataPathProvider(string root)
        {
            ArcaneLauncherFolder = Path.Combine(root, "Arcane", "Launcher");
            LegacyLauncherFolder = Path.Combine(root, "MythicTale", "Launcher");
        }

        public string ArcaneLauncherFolder { get; }
        public string LegacyLauncherFolder { get; }
    }
}
