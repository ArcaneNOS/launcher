using Launcher.Domain.Accounts;

namespace Launcher.Application.Auth;

public sealed record SavedCredentials(
    string AccountId,
    string Username,
    string Password,
    string DisplayName,
    long? AccountNumericId)
{
    public SavedCredentials(string username, string password)
        : this(
            LauncherAccountProfile.CreateStableId(null, username),
            username,
            password,
            username,
            null)
    {
    }
}
