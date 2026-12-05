using Launcher.Application.Common;

namespace Launcher.Application.Auth;

public interface IAutoSignInUseCase
{
    Task<ApplicationResult<AuthResult>> ExecuteAsync(
        string? accountId = null,
        CancellationToken cancellationToken = default);
}
