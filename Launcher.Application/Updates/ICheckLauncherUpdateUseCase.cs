using Launcher.Application.Common;

namespace Launcher.Application.Updates;

public interface ICheckLauncherUpdateUseCase
{
    Task<ApplicationResult<bool>> ExecuteAsync(CancellationToken cancellationToken = default);
}
