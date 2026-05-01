using Launcher.Application.Auth;

namespace Launcher.Application.Abstractions;

public interface IAuthGateway
{
    Task<AuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken);
}
