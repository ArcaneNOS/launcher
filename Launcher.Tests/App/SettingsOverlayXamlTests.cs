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
    public void MainWindowAccountDropdownDoesNotRepeatSavedAccountNames()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml"));
        var codeBehind = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml.cs"));

        Assert.DoesNotContain("x:Name=\"AccountDropdownItemsPanel\"", xaml);
        Assert.DoesNotContain("x:Name=\"AddAccountDropdownButton\"", xaml);
        Assert.DoesNotContain("x:Name=\"AddAccountTopButton\"", xaml);
        Assert.DoesNotContain("CreateAccountDropdownButton", codeBehind);
        Assert.DoesNotContain("SavedAccountButton_Click", codeBehind);
        Assert.Contains("RefreshAccountDropdown", codeBehind);
    }

    [Fact]
    public void MainWindowAccountDropdownShowsWebsiteAboveLogout()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml"));

        var websiteIndex = xaml.IndexOf("x:Name=\"WebsiteDropdownButton\"", StringComparison.Ordinal);
        var logoutIndex = xaml.IndexOf("x:Name=\"LogoutDropdownButton\"", StringComparison.Ordinal);

        Assert.True(websiteIndex >= 0, "Website dropdown button is missing.");
        Assert.True(logoutIndex >= 0, "Logout dropdown button is missing.");
        Assert.True(websiteIndex < logoutIndex, "Website dropdown button should be declared before Logout.");
        Assert.True(
            ExtractTopMargin(xaml, "WebsiteDropdownButton") < ExtractTopMargin(xaml, "LogoutDropdownButton"),
            "Website dropdown button should be positioned above Logout.");
    }

    [Fact]
    public void SettingsOverlayExposesOnlyLinkedAccountManagement()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml"));
        var codeBehind = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml.cs"));

        Assert.Contains("Id = \"Accounts\"", codeBehind);
        Assert.Contains("x:Name=\"AccountsSettingsContent\"", xaml);
        Assert.Contains("x:Name=\"AccountSettingsItemsPanel\"", xaml);
        Assert.DoesNotContain("x:Name=\"SettingsAccountAddButton\"", xaml);
        Assert.DoesNotContain("Click=\"AddAccountButton_Click\"", xaml);
        Assert.Contains("Source=\"/images/launcher/download_button.png\"", xaml);
        Assert.Contains("Value=\"/images/launcher/download_button_active.png\"", xaml);
        Assert.Contains("RemoveAccountButton_Click", codeBehind);
        Assert.Contains("RefreshAccountsSettingsControls", codeBehind);
        Assert.Contains("account.IsLinkedAccount", codeBehind);
        Assert.Contains("account.LinkedOwnerAccountId == currentOwnerAccountId.Value", codeBehind);
        Assert.Contains(".Take(1)", codeBehind);
        Assert.Contains("targetAccount is null", codeBehind);
        Assert.Contains("!targetAccount.IsLinkedAccount", codeBehind);
        Assert.Contains("AccountSettingsItemsPanel.FindResource(\"SettingsBrowseButtonStyle\")", codeBehind);
        Assert.DoesNotContain("Style = (Style)FindResource(\"SettingsBrowseButtonStyle\")", codeBehind);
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

    [Fact]
    public void SettingsButtonStaysClickableDuringDownloadsButSaveActionsAreDisabled()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml"));

        var settingsButton = ExtractElement(xaml, "Button", "SettingsButton");
        var saveButton = ExtractElement(xaml, "Button", "SettingsSaveButton");
        var defaultButton = ExtractElement(xaml, "Button", "SettingsDefaultButton");

        Assert.DoesNotContain("IsEnabled=\"{Binding CanOpenSettings}\"", settingsButton);
        Assert.Contains("IsEnabled=\"{Binding CanOpenSettings}\"", saveButton);
        Assert.Contains("IsEnabled=\"{Binding CanOpenSettings}\"", defaultButton);
    }

    [Fact]
    public void SettingsButtonShowsLocalizedDownloadFirstMessageWhenSettingsAreLocked()
    {
        var codeBehind = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml.cs"));

        var handler = ExtractMethod(codeBehind, "SettingsButton_Click");
        var lockCheckIndex = handler.IndexOf("if (IsSettingsLocked())", StringComparison.Ordinal);
        var messageIndex = handler.IndexOf("\"Main.Settings.DownloadFirst\"", StringComparison.Ordinal);
        var returnIndex = handler.IndexOf("return;", StringComparison.Ordinal);

        Assert.True(lockCheckIndex >= 0);
        Assert.True(messageIndex > lockCheckIndex);
        Assert.True(returnIndex > messageIndex);
    }

    [Theory]
    [InlineData("SettingsButton_Click")]
    [InlineData("SettingsSaveButton_Click")]
    [InlineData("SettingsDefaultButton_Click")]
    [InlineData("RemoveAccountButton_Click")]
    public void SettingsUpdateHandlersReturnWhenSettingsAreLocked(string handlerName)
    {
        var codeBehind = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml.cs"));

        var handler = ExtractMethod(codeBehind, handlerName);

        Assert.Contains("if (IsSettingsLocked())", handler);
    }

    [Fact]
    public void SettingsLockIncludesRepairingState()
    {
        var codeBehind = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml.cs"));

        var method = ExtractMethod(codeBehind, "IsSettingsLocked");

        Assert.Contains("GameState.Repairing", method);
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

    private static double ExtractTopMargin(string xaml, string elementName)
    {
        var button = ExtractElement(xaml, "Button", elementName);
        const string marginMarker = "Margin=\"";
        var marginStart = button.IndexOf(marginMarker, StringComparison.Ordinal);
        Assert.True(marginStart >= 0, $"{elementName} margin is missing.");

        var valueStart = marginStart + marginMarker.Length;
        var valueEnd = button.IndexOf('"', valueStart);
        Assert.True(valueEnd > valueStart, $"{elementName} margin value is malformed.");

        var parts = button[valueStart..valueEnd].Split(',');
        Assert.True(parts.Length == 4, $"{elementName} margin should have four values.");
        return double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string ExtractElement(string xaml, string elementName, string xName)
    {
        var marker = $"x:Name=\"{xName}\"";
        var nameIndex = xaml.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(nameIndex >= 0, $"{xName} is missing.");

        var start = xaml.LastIndexOf($"<{elementName}", nameIndex, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{xName} opening tag is missing.");

        var selfClosingEnd = xaml.IndexOf("/>", nameIndex, StringComparison.Ordinal);
        var end = xaml.IndexOf($"</{elementName}>", nameIndex, StringComparison.Ordinal);
        if (selfClosingEnd >= 0 && (end < 0 || selfClosingEnd < end))
            return xaml[start..(selfClosingEnd + 2)];

        Assert.True(end > start, $"{xName} closing tag is missing.");
        return xaml[start..end];
    }

    private static string ExtractMethod(string source, string methodName)
    {
        var marker = $" {methodName}(";
        var nameIndex = source.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(nameIndex >= 0, $"{methodName} is missing.");

        var signatureStart = source.LastIndexOf('\n', nameIndex);
        Assert.True(signatureStart >= 0, $"{methodName} signature is malformed.");
        var nextMethodStart = source.IndexOf("\n    private ", nameIndex + marker.Length, StringComparison.Ordinal);
        Assert.True(nextMethodStart > signatureStart, $"Could not find the end of {methodName}.");
        return source[signatureStart..nextMethodStart];
    }
}
