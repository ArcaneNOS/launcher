using Launcher.Application.Common;
using Launcher.Domain.Game;

namespace Launcher.Application.Game;

public interface IInitializeHomeUseCase
{
    Task<ApplicationResult<GameInfo>> ExecuteAsync(CancellationToken cancellationToken = default);
}
