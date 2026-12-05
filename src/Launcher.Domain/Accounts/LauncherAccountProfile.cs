using System.Text.Json.Serialization;

namespace Launcher.Domain.Accounts;

public sealed class LauncherAccountProfile
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("username")] public string Username { get; set; } = string.Empty;
    [JsonPropertyName("displayName")] public string DisplayName { get; set; } = string.Empty;
    [JsonPropertyName("accountId")] public long? AccountId { get; set; }
    [JsonPropertyName("isLinkedAccount")] public bool IsLinkedAccount { get; set; }
    [JsonPropertyName("linkedOwnerAccountId")] public long? LinkedOwnerAccountId { get; set; }
    [JsonPropertyName("lastUsedAt")] public DateTimeOffset LastUsedAt { get; set; } = DateTimeOffset.UtcNow;

    public static string CreateStableId(long? accountId, string username)
    {
        if (accountId is not null)
            return $"account:{accountId.Value}";

        var normalizedUsername = string.IsNullOrWhiteSpace(username)
            ? "unknown"
            : username.Trim().ToLowerInvariant();

        return $"username:{normalizedUsername}";
    }

    public static LauncherAccountProfile FromCredentials(
        string accountId,
        string username,
        string displayName,
        long? numericAccountId,
        bool isLinkedAccount = false,
        long? linkedOwnerAccountId = null)
    {
        return new LauncherAccountProfile
        {
            Id = accountId,
            Username = username,
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? username : displayName,
            AccountId = numericAccountId,
            IsLinkedAccount = isLinkedAccount,
            LinkedOwnerAccountId = linkedOwnerAccountId,
            LastUsedAt = DateTimeOffset.UtcNow
        };
    }
}
