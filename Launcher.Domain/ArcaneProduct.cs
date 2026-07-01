namespace Launcher.Domain;

public static class ArcaneProduct
{
    public const string GameName = "Arcane";
    public const string LauncherFolderName = "Launcher";
    public const string DefaultGameExecutableName = "Arcane.exe";
    public const string LocalGameExecutableName = "localhost.exe";
    public const string DefaultGameLaunchArgument = "EntwellNostaleClient";

#if LOCALHOST
    // Localhost build: isolate settings/accounts/mutex from the production launcher and
    // point the game install at the patched local client folder.
    public const string LauncherTitle = "Arcane launcher (localhost)";
    public const string SingleInstanceMutexName = "ArcaneLauncherLocalhost";
    public const string CompanyFolderName = "ArcaneLocalhost";
    public const string DefaultGameInstallPath = @"C:\ArcaneLocalhost";
#else
    public const string LauncherTitle = "Arcane launcher";
    public const string SingleInstanceMutexName = "ArcaneLauncher";
    public const string CompanyFolderName = "Arcane";
    public const string DefaultGameInstallPath = @"C:\Arcane";
#endif
}
