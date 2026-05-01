using Launcher.Domain.Settings;

namespace Launcher.Application.Abstractions;

public interface ISettingsRepository
{
    Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken);

    Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken);
}
