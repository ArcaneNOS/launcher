namespace Launcher.Tests.Startup;

public sealed class AppStartupSourceTests
{
    [Fact]
    public void StartupAttemptsSavedCredentialsEvenWhenLegacyAutoLoginFlagIsFalse()
    {
        var appSource = RepositoryFiles.Read("src/Launcher.App/App.xaml.cs");

        Assert.Contains("ICredentialStore", appSource);
        Assert.Contains("HasSavedCredentials", appSource);
        Assert.Contains("settingsState.Current.AutoLoginEnabled || hasSavedCredentials", appSource);
    }

    [Fact]
    public void StartupLogsLauncherBinaryIdentityForFieldDiagnostics()
    {
        var appSource = RepositoryFiles.Read("src/Launcher.App/App.xaml.cs");

        Assert.Contains("LogLauncherIdentity", appSource);
        Assert.Contains("Launcher binary identity", appSource);
        Assert.Contains("Launcher infrastructure identity", appSource);
        Assert.Contains("Environment.ProcessPath", appSource);
        Assert.Contains("FileVersionInfo.GetVersionInfo", appSource);
        Assert.Contains("typeof(CdnCloudStorage).Assembly", appSource);
        Assert.Contains("ManifestModule.ModuleVersionId", appSource);
    }

    [Fact]
    public void StartupRegistersUnhandledExceptionLoggingForFieldDiagnostics()
    {
        var appSource = RepositoryFiles.Read("src/Launcher.App/App.xaml.cs");

        Assert.Contains("RegisterUnhandledExceptionLogging", appSource);
        Assert.Contains("DispatcherUnhandledException", appSource);
        Assert.Contains("AppDomain.CurrentDomain.UnhandledException", appSource);
        Assert.Contains("TaskScheduler.UnobservedTaskException", appSource);
        Assert.Contains("Unhandled dispatcher exception", appSource);
    }
}
