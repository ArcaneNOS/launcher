using System.Text.Json;
using Launcher.Domain.Accounts;
using Launcher.Domain.Game;
using Launcher.Domain.Settings;
using Launcher.Infrastructure.Settings;

namespace Launcher.Tests.Infrastructure;

public sealed class SettingsRepositoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ArcaneSettingsTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void DefaultsUseArcaneFolderAndKeepUpdatesEnabled()
    {
        var settings = new LauncherSettings();

        Assert.Equal(@"C:\Arcane", settings.InstallPath);
        Assert.True(settings.AutoUpdate);
        Assert.True(settings.GameUpdatesEnabled);
        Assert.Equal("http://148.251.9.172:6000", settings.AuthServerUrl);
        Assert.Equal("https://api.arcanegn.com", settings.NewsApiUrl);
    }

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

    [Fact]
    public async Task LoadReEnablesUpdateModeAndPreservesCachedUpdateState()
    {
        var paths = new FakeAppDataPathProvider(_root);
        Directory.CreateDirectory(paths.ArcaneLauncherFolder);
        await File.WriteAllTextAsync(
            Path.Combine(paths.ArcaneLauncherFolder, "settings.json"),
            JsonSerializer.Serialize(new LauncherSettings
            {
                AutoUpdate = false,
                GameUpdatesEnabled = false,
                CachedGameState = GameState.UpdateAvailable,
                InstallPath = @"D:\Arcane"
            }));

        var repository = new SettingsRepository(paths);

        var settings = await repository.LoadAsync(CancellationToken.None);

        Assert.True(settings.AutoUpdate);
        Assert.True(settings.GameUpdatesEnabled);
        Assert.Equal(GameState.UpdateAvailable, settings.CachedGameState);
        Assert.Equal(@"D:\Arcane", settings.InstallPath);
    }

    [Fact]
    public async Task SaveReEnablesUpdateMode()
    {
        var paths = new FakeAppDataPathProvider(_root);
        var repository = new SettingsRepository(paths);

        await repository.SaveAsync(new LauncherSettings
        {
            AutoUpdate = false,
            GameUpdatesEnabled = false,
            CachedGameState = GameState.UpdateAvailable
        }, CancellationToken.None);

        var json = await File.ReadAllTextAsync(Path.Combine(paths.ArcaneLauncherFolder, "settings.json"));
        var saved = JsonSerializer.Deserialize<LauncherSettings>(json)!;
        Assert.True(saved.AutoUpdate);
        Assert.True(saved.GameUpdatesEnabled);
        Assert.Equal(GameState.UpdateAvailable, saved.CachedGameState);
    }

    [Fact]
    public async Task LoadNormalizesOldServerUrlsToProductionEndpoints()
    {
        var paths = new FakeAppDataPathProvider(_root);
        Directory.CreateDirectory(paths.ArcaneLauncherFolder);
        await File.WriteAllTextAsync(
            Path.Combine(paths.ArcaneLauncherFolder, "settings.json"),
            JsonSerializer.Serialize(new LauncherSettings
            {
                AuthServerUrl = "http://old-auth.example.invalid:6000",
                NewsApiUrl = "http://old-news.example.invalid:5000"
            }));

        var repository = new SettingsRepository(paths);

        var settings = await repository.LoadAsync(CancellationToken.None);

        Assert.Equal("http://148.251.9.172:6000", settings.AuthServerUrl);
        Assert.Equal("https://api.arcanegn.com", settings.NewsApiUrl);
    }

    [Fact]
    public async Task LoadDeduplicatesSavedAccountsById()
    {
        var paths = new FakeAppDataPathProvider(_root);
        Directory.CreateDirectory(paths.ArcaneLauncherFolder);
        await File.WriteAllTextAsync(
            Path.Combine(paths.ArcaneLauncherFolder, "settings.json"),
            JsonSerializer.Serialize(new LauncherSettings
            {
                SelectedAccountId = "account:42",
                SavedAccounts =
                [
                    new LauncherAccountProfile
                    {
                        Id = "account:42",
                        Username = "old",
                        DisplayName = "Old",
                        AccountId = 42,
                        LastUsedAt = DateTimeOffset.UtcNow.AddDays(-1)
                    },
                    new LauncherAccountProfile
                    {
                        Id = "account:42",
                        Username = "new",
                        DisplayName = "New",
                        AccountId = 42,
                        LastUsedAt = DateTimeOffset.UtcNow
                    }
                ]
            }));

        var repository = new SettingsRepository(paths);

        var settings = await repository.LoadAsync(CancellationToken.None);

        var account = Assert.Single(settings.SavedAccounts);
        Assert.Equal("account:42", account.Id);
        Assert.Equal("new", account.Username);
        Assert.Equal("account:42", settings.SelectedAccountId);
    }

    [Fact]
    public async Task LoadFallsBackSelectedAccountWhenSavedAccountWasRemoved()
    {
        var paths = new FakeAppDataPathProvider(_root);
        Directory.CreateDirectory(paths.ArcaneLauncherFolder);
        await File.WriteAllTextAsync(
            Path.Combine(paths.ArcaneLauncherFolder, "settings.json"),
            JsonSerializer.Serialize(new LauncherSettings
            {
                SelectedAccountId = "missing",
                SavedAccounts =
                [
                    LauncherAccountProfile.FromCredentials("account:7", "seven", "Seven", 7)
                ]
            }));

        var repository = new SettingsRepository(paths);

        var settings = await repository.LoadAsync(CancellationToken.None);

        Assert.Equal("account:7", settings.SelectedAccountId);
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
