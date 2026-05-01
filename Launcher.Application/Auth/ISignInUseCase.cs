using Launcher.Application.Common;

namespace Launcher.Application.Auth;

public interface ISignInUseCase
{
    Task<ApplicationResult<AuthResult>> ExecuteAsync(SignInRequest request, CancellationToken cancellationToken = default);
}
