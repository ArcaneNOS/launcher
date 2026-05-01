using Launcher.Application.Common;
using Launcher.Domain.Game;

namespace Launcher.Application.Game;

public interface IPlayGameUseCase
{
    Task<ApplicationResult<PlayGameResult>> ExecuteAsync(
        string? token = null,
        string? accountName = null,
        CancellationToken cancellationToken = default);
}
