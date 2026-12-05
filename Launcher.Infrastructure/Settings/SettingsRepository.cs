using System.Diagnostics;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Domain;
using Launcher.Domain.Accounts;
using Launcher.Domain.Settings;

namespace Launcher.Infrastructure.Settings;

public sealed class SettingsRepository : ISettingsRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly IAppDataPathProvider _paths;

    public SettingsRepository(IAppDataPathProvider paths)
    {
        _paths = paths;
    }

    public async Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken)
    {
        var arcanePath = GetArcaneSettingsPath();
        var legacyPath = GetLegacySettingsPath();

        if (File.Exists(arcanePath))
        {
            return Normalize(await ReadSettingsOrDefaultAsync(arcanePath, cancellationToken));
        }

        if (File.Exists(legacyPath))
        {
            return Normalize(await ReadSettingsOrDefaultAsync(legacyPath, cancellationToken));
        }

        return Normalize(new LauncherSettings());
    }

    public async Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(Normalize(settings), SerializerOptions);
        await AtomicFile.WriteAsync(GetArcaneSettingsPath(), json, cancellationToken);
    }

    private static async Task<LauncherSettings> ReadSettingsOrDefaultAsync(
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var file = AtomicFile.OpenRead(path);
            using var reader = new StreamReader(file);
            var json = await reader.ReadToEndAsync(cancellationToken);
            return JsonSerializer.Deserialize<LauncherSettings>(json) ?? new LauncherSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[SettingsRepository] Failed to read settings: {ex.Message}");
            return new LauncherSettings();
        }
    }

    private static LauncherSettings Normalize(LauncherSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.InstallPath))
            settings.InstallPath = ArcaneProduct.DefaultGameInstallPath;

        settings.AutoUpdate = true;
#if !LOCALHOST
        settings.GameUpdatesEnabled = true;
#endif

        settings.SavedAccounts ??= new List<LauncherAccountProfile>();
        settings.SavedAccounts = settings.SavedAccounts
            .Where(account => !string.IsNullOrWhiteSpace(account?.Id))
            .GroupBy(account => account.Id, StringComparer.Ordinal)
            .Select(group => group.OrderByDescending(account => account.LastUsedAt).First())
            .OrderByDescending(account => account.LastUsedAt)
            .ToList();

        if (!string.IsNullOrWhiteSpace(settings.SelectedAccountId) &&
            settings.SavedAccounts.All(account => account.Id != settings.SelectedAccountId))
        {
            settings.SelectedAccountId = settings.SavedAccounts.FirstOrDefault()?.Id;
        }

        return settings;
    }

    private string GetArcaneSettingsPath()
    {
        return Path.Combine(_paths.ArcaneLauncherFolder, "settings.json");
    }

    private string GetLegacySettingsPath()
    {
        return Path.Combine(_paths.LegacyLauncherFolder, "settings.json");
    }
}
