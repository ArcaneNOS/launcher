using System.Diagnostics;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Domain;
using Launcher.Domain.Accounts;
using Launcher.Domain.Game;
using Launcher.Domain.Settings;

namespace Launcher.Infrastructure.Settings;

public sealed class SettingsRepository : ISettingsRepository
{
    private const bool ForceLauncherUpdatesEnabled = true;
#if LOCALHOST
    // Localhost build runs entirely from local files: never force the CDN-backed game
    // update path on, so GameUpdatesEnabled stays false and no manifest/download is fetched.
    private const bool ForceGameUpdatesEnabled = false;
#else
    private const bool ForceGameUpdatesEnabled = true;
#endif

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
        Directory.CreateDirectory(_paths.ArcaneLauncherFolder);
        var json = JsonSerializer.Serialize(Normalize(settings), SerializerOptions);
        await File.WriteAllTextAsync(GetArcaneSettingsPath(), json, cancellationToken);
    }

    private async Task<LauncherSettings> ReadSettingsOrDefaultAsync(
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            var json = await File.ReadAllTextAsync(path, cancellationToken);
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

        if (ForceLauncherUpdatesEnabled)
            settings.AutoUpdate = true;

        if (ForceGameUpdatesEnabled)
            settings.GameUpdatesEnabled = true;

        var defaults = new LauncherSettings();
        settings.AuthServerUrl = defaults.AuthServerUrl;
        settings.NewsApiUrl = defaults.NewsApiUrl;
        settings.NewsManifestUrl = defaults.NewsManifestUrl;
        settings.SavedAccounts ??= new List<LauncherAccountProfile>();
        settings.SavedAccounts = settings.SavedAccounts
            .Where(account => !string.IsNullOrWhiteSpace(account.Id))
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
