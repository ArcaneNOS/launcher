using Launcher.Domain.Accounts;
using System.Text.Json.Serialization;

namespace Launcher.Application.Auth;

[method: JsonConstructor]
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
