using Launcher.Domain.Settings;

namespace Launcher.Application.Abstractions;

public interface IConfigDatSettingsService
{
    bool TryLoad(string installPath, LauncherSettings settings, out string errorMessage);
    bool TrySave(string installPath, LauncherSettings settings, out string errorMessage);
}
