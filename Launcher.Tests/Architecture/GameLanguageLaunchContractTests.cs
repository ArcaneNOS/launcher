namespace Launcher.Tests.Architecture;

public sealed class GameLanguageLaunchContractTests
{
    [Fact]
    public void GameforgeLaunchDoesNotPassClientLanguageArgument()
    {
        var root = FindRepositoryRoot();
        var emulator = File.ReadAllText(Path.Combine(
            root,
            "Launcher.Infrastructure",
            "Gameforge",
            "GameforgeLauncherEmulator.cs"));

        Assert.Contains("Arguments = \"gf\"", emulator);
        Assert.DoesNotContain("GameLanguage", emulator);
        Assert.DoesNotContain("_gameLanguage", emulator);
        Assert.DoesNotContain("$\"gf", emulator);
    }

    [Fact]
    public void LauncherSettingsDoNotExposeClientLanguage()
    {
        var root = FindRepositoryRoot();
        var settings = File.ReadAllText(Path.Combine(root, "Launcher.Domain", "Settings", "LauncherSettings.cs"));
        var settingsViewModel = File.ReadAllText(Path.Combine(root, "Launcher.Presentation", "ViewModels", "SettingsViewModel.cs"));
        var settingsPage = File.ReadAllText(Path.Combine(root, "Launcher.App", "Views", "Pages", "SettingsPage.xaml"));

        Assert.DoesNotContain("GameLanguage", settings);
        Assert.DoesNotContain("SelectedGameLanguage", settingsViewModel);
        Assert.DoesNotContain("ShowGameLanguageWarning", settingsViewModel);
        Assert.DoesNotContain("AvailableGameLanguages", settingsViewModel);
        Assert.DoesNotContain("Settings.GameLanguage", settingsPage);
        Assert.DoesNotContain("Warning.GameLanguage", settingsPage);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Launcher.sln")))
                return directory.FullName;

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find repository root.");
    }
}
