using Launcher.Domain;

namespace Launcher.Infrastructure.Settings;

public sealed class AppDataPathProvider : IAppDataPathProvider
{
    private const string LegacyCompanyFolderName = "MythicTale";

    public string ArcaneLauncherFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        ArcaneProduct.CompanyFolderName,
        ArcaneProduct.LauncherFolderName);

    public string LegacyLauncherFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        LegacyCompanyFolderName,
        ArcaneProduct.LauncherFolderName);
}
