using Launcher.Application.Common;

namespace Launcher.Application.Auth;

public interface ILoadSavedCredentialsUseCase
{
    Task<ApplicationResult<SavedSignInPreferences>> ExecuteAsync(
        CancellationToken cancellationToken = default);
}
