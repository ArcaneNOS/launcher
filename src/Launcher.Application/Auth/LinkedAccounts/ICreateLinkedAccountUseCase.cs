using Launcher.Application.Common;

namespace Launcher.Application.Auth;

public interface ICreateLinkedAccountUseCase
{
    Task<ApplicationResult<AuthResult>> ExecuteAsync(
        string ownerToken,
        long ownerAccountId,
        string username,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<AuthResult>> SyncExistingAsync(
        string ownerToken,
        long ownerAccountId,
        CancellationToken cancellationToken = default);
}
