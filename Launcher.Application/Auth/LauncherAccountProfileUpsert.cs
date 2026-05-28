using Launcher.Domain.Accounts;

namespace Launcher.Application.Auth;

internal static class LauncherAccountProfileUpsert
{
    public static void Upsert(
        List<LauncherAccountProfile> accounts,
        string accountId,
        string username,
        string displayName,
        long? numericAccountId)
    {
        var existing = accounts
            .Where(account => Matches(account, accountId, numericAccountId))
            .OrderByDescending(account => account.IsLinkedAccount)
            .ThenByDescending(account => account.LastUsedAt)
            .FirstOrDefault();

        accounts.RemoveAll(account => Matches(account, accountId, numericAccountId));
        accounts.Add(LauncherAccountProfile.FromCredentials(
            accountId,
            username,
            displayName,
            numericAccountId,
            existing?.IsLinkedAccount ?? false,
            existing?.LinkedOwnerAccountId));
    }

    private static bool Matches(
        LauncherAccountProfile account,
        string accountId,
        long? numericAccountId)
    {
        return string.Equals(account.Id, accountId, StringComparison.Ordinal) ||
               (numericAccountId.HasValue && account.AccountId == numericAccountId.Value);
    }
}
