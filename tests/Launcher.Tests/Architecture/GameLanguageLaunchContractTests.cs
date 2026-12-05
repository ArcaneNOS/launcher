namespace Launcher.Tests.Architecture;

public sealed class GameLanguageLaunchContractTests
{
    [Fact]
    public void GameforgeLaunchDoesNotPassClientLanguageArgument()
    {
        var emulator = RepositoryFiles.Read("src/Launcher.Infrastructure/Gameforge/GameforgeLauncherEmulator.cs");

        Assert.Contains("Arguments = \"gf\"", emulator);
        Assert.DoesNotContain("GameLanguage", emulator);
        Assert.DoesNotContain("_gameLanguage", emulator);
        Assert.DoesNotContain("$\"gf", emulator);
    }

    [Fact]
    public void LauncherSettingsDoNotExposeClientLanguage()
    {
        var settings = RepositoryFiles.Read("src/Launcher.Domain/Settings/LauncherSettings.cs");
        var settingsViewModel = RepositoryFiles.Read("src/Launcher.Presentation/Settings/SettingsViewModel.cs");
        var settingsPage = RepositoryFiles.Read("src/Launcher.App/Settings/SettingsPage.xaml");

        Assert.DoesNotContain("GameLanguage", settings);
        Assert.DoesNotContain("SelectedGameLanguage", settingsViewModel);
        Assert.DoesNotContain("ShowGameLanguageWarning", settingsViewModel);
        Assert.DoesNotContain("AvailableGameLanguages", settingsViewModel);
        Assert.DoesNotContain("Settings.GameLanguage", settingsPage);
        Assert.DoesNotContain("Warning.GameLanguage", settingsPage);
    }
}
