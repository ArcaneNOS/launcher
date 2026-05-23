using Launcher.Application.Auth;

namespace Launcher.Application.Abstractions;

public interface IAuthGateway
{
    Task<AuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken);

    Task<LinkedAccountResult> CreateLinkedAccountAsync(string token, string username, CancellationToken cancellationToken)
    {
        return Task.FromResult(LinkedAccountResult.Failed("Auth.LinkedAccountUnavailable", "Linked accounts are not supported by this authentication gateway."));
    }

    Task<LinkedAccountResult> GetLinkedAccountAsync(string token, CancellationToken cancellationToken)
    {
        return Task.FromResult(LinkedAccountResult.Failed("Auth.LinkedAccountNotFound", "No linked account exists for this account."));
    }
}
