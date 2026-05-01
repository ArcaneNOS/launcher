using System.Diagnostics;
using System.Text.Json;
using Launcher.Application.Abstractions;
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
            return await ReadSettingsOrDefaultAsync(arcanePath, cancellationToken);
        }

        if (File.Exists(legacyPath))
        {
            return await ReadSettingsOrDefaultAsync(legacyPath, cancellationToken);
        }

        return new LauncherSettings();
    }

    public async Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_paths.ArcaneLauncherFolder);
        var json = JsonSerializer.Serialize(settings, SerializerOptions);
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

    private string GetArcaneSettingsPath()
    {
        return Path.Combine(_paths.ArcaneLauncherFolder, "settings.json");
    }

    private string GetLegacySettingsPath()
    {
        return Path.Combine(_paths.LegacyLauncherFolder, "settings.json");
    }
}
