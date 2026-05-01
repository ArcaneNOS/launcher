namespace Launcher.Infrastructure.Settings;

public interface IAppDataPathProvider
{
    string ArcaneLauncherFolder { get; }
    string LegacyLauncherFolder { get; }
}
