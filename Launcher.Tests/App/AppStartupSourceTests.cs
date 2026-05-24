namespace Launcher.Tests.App;

public sealed class AppStartupSourceTests
{
    [Fact]
    public void StartupAttemptsSavedCredentialsEvenWhenLegacyAutoLoginFlagIsFalse()
    {
        var appSource = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "App.xaml.cs"));

        Assert.Contains("ICredentialStore", appSource);
        Assert.Contains("HasSavedCredentials", appSource);
        Assert.Contains("settingsState.Current.AutoLoginEnabled || hasSavedCredentials", appSource);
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
