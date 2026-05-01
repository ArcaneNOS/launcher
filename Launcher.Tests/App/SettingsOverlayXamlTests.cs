namespace Launcher.Tests.App;

public sealed class SettingsOverlayXamlTests
{
    [Fact]
    public void SettingsOverlayExposesLauncherAndGameUpdateToggles()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml"));
        var codeBehind = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml.cs"));

        Assert.Contains("x:Name=\"LauncherUpdatesEnabledCheckBox\"", xaml);
        Assert.Contains("x:Name=\"GameUpdatesEnabledCheckBox\"", xaml);
        Assert.Contains("LauncherUpdatesEnabledCheckBox.IsChecked = settings.AutoUpdate", codeBehind);
        Assert.Contains("_settingsState.Current.AutoUpdate = LauncherUpdatesEnabledCheckBox.IsChecked == true", codeBehind);
        Assert.Contains("GameUpdatesEnabledCheckBox.IsChecked = settings.GameUpdatesEnabled", codeBehind);
        Assert.Contains("_settingsState.Current.GameUpdatesEnabled = GameUpdatesEnabledCheckBox.IsChecked == true", codeBehind);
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
