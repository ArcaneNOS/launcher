using Launcher.Application.Common;
using Launcher.Domain.Settings;

namespace Launcher.Application.Settings;

public interface ISaveSettingsUseCase
{
    Task<ApplicationResult<LauncherSettings>> ExecuteAsync(
        LauncherSettings settings,
        CancellationToken cancellationToken = default);
}
