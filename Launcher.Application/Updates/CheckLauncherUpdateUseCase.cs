using Launcher.Application.Abstractions;
using Launcher.Application.Common;

namespace Launcher.Application.Updates;

public sealed class CheckLauncherUpdateUseCase : ICheckLauncherUpdateUseCase
{
    private readonly ILauncherUpdateService _launcherUpdateService;

    public CheckLauncherUpdateUseCase(ILauncherUpdateService launcherUpdateService)
    {
        _launcherUpdateService = launcherUpdateService;
    }

    public async Task<ApplicationResult<bool>> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var isUpdateAvailable = await _launcherUpdateService.CheckForUpdatesAsync(cancellationToken);

        return ApplicationResult<bool>.Ok(isUpdateAvailable);
    }
}
