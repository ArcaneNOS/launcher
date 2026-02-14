using Launcher.Models;

namespace Launcher.Services.Interfaces;

public interface IConfigDatSettingsService
{
    bool TryLoad(string installPath, LauncherSettings settings, out string errorMessage);
    bool TrySave(string installPath, LauncherSettings settings, out string errorMessage);
}
