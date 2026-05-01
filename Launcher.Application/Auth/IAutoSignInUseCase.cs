using Launcher.Application.Common;

namespace Launcher.Application.Auth;

public interface IAutoSignInUseCase
{
    Task<ApplicationResult<AuthResult>> ExecuteAsync(CancellationToken cancellationToken = default);
}
