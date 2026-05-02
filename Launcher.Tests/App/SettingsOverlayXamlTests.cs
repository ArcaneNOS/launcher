namespace Launcher.Tests.App;

public sealed class SettingsOverlayXamlTests
{
    [Fact]
    public void SettingsOverlayDoesNotExposeUpdateToggles()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml"));
        var codeBehind = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml.cs"));

        Assert.DoesNotContain("LauncherUpdatesEnabledCheckBox", xaml);
        Assert.DoesNotContain("GameUpdatesEnabledCheckBox", xaml);
        Assert.DoesNotContain("LauncherUpdatesEnabledCheckBox", codeBehind);
        Assert.DoesNotContain("GameUpdatesEnabledCheckBox", codeBehind);
    }

    [Fact]
    public void AppProjectUsesArcaneLogoIcon()
    {
        var root = FindRepositoryRoot();
        var project = File.ReadAllText(Path.Combine(root, "Launcher.App", "Launcher.App.csproj"));
        var mainWindow = File.ReadAllText(Path.Combine(root, "Launcher.App", "MainWindow.xaml"));

        Assert.Contains("<ApplicationIcon>app.ico</ApplicationIcon>", project);
        Assert.True(File.Exists(Path.Combine(root, "Launcher.App", "app.ico")));
        Assert.Contains("Icon=\"app.ico\"", mainWindow);
    }

    [Fact]
    public void SettingsSaveButtonClosesOverlayBeforeAsyncSaveWork()
    {
        var codeBehind = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml.cs"));

        var saveHandlerStart = codeBehind.IndexOf("private async void SettingsSaveButton_Click", StringComparison.Ordinal);
        Assert.True(saveHandlerStart >= 0);
        var defaultHandlerStart = codeBehind.IndexOf("private async void SettingsDefaultButton_Click", StringComparison.Ordinal);
        Assert.True(defaultHandlerStart > saveHandlerStart);

        var saveHandler = codeBehind[saveHandlerStart..defaultHandlerStart];
        var closeCallIndex = saveHandler.IndexOf("SetSettingsOverlayVisible(false);", StringComparison.Ordinal);
        var saveCallIndex = saveHandler.IndexOf("await _settingsState.SaveAsync();", StringComparison.Ordinal);

        Assert.True(closeCallIndex >= 0);
        Assert.True(saveCallIndex >= 0);
        Assert.True(closeCallIndex < saveCallIndex);
    }

    [Fact]
    public void SettingsSaveButtonRefreshesGameStateAfterSaving()
    {
        var codeBehind = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml.cs"));

        var saveHandlerStart = codeBehind.IndexOf("private async void SettingsSaveButton_Click", StringComparison.Ordinal);
        Assert.True(saveHandlerStart >= 0);
        var defaultHandlerStart = codeBehind.IndexOf("private async void SettingsDefaultButton_Click", StringComparison.Ordinal);
        Assert.True(defaultHandlerStart > saveHandlerStart);

        var saveHandler = codeBehind[saveHandlerStart..defaultHandlerStart];
        var saveCallIndex = saveHandler.IndexOf("await _settingsState.SaveAsync();", StringComparison.Ordinal);
        var refreshCallIndex = saveHandler.IndexOf("await _gameService.CheckForUpdatesAsync();", StringComparison.Ordinal);

        Assert.True(saveCallIndex >= 0);
        Assert.True(refreshCallIndex >= 0);
        Assert.True(saveCallIndex < refreshCallIndex);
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
