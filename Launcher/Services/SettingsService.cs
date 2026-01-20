using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Launcher.Models;
using Launcher.Services.Interfaces;

namespace Launcher.Services;

/// <summary>
///     Service for managing launcher settings with JSON persistence.
/// </summary>
public class SettingsService : ISettingsService
{
    private readonly string _settingsPath;

    public SettingsService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var launcherFolder = Path.Combine(appData, "MythicTale", "Launcher");
        Directory.CreateDirectory(launcherFolder);
        _settingsPath = Path.Combine(launcherFolder, "settings.json");

        // Default installation path
        Settings.InstallPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "MythicTale");
    }

    public LauncherSettings Settings { get; private set; } = new();

    public async Task LoadAsync()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = await File.ReadAllTextAsync(_settingsPath);
                Settings = JsonSerializer.Deserialize<LauncherSettings>(json) ?? new LauncherSettings();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SettingsService] Failed to load settings: {ex.Message}");
            Settings = new LauncherSettings();
        }
    }

    public async Task SaveAsync()
    {
        try
        {
            var json = JsonSerializer.Serialize(Settings, new JsonSerializerOptions
            {
                WriteIndented = true
            });
            await File.WriteAllTextAsync(_settingsPath, json);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SettingsService] Failed to save settings: {ex.Message}");
        }
    }

    public void SetInstallPath(string path)
    {
        Settings.InstallPath = path;
    }

    public void SetTheme(LauncherTheme theme)
    {
        Settings.Theme = theme;
    }

    public void SetAutoUpdate(bool enabled)
    {
        Settings.AutoUpdate = enabled;
    }

    public void SetMinimizeToTray(bool enabled)
    {
        Settings.MinimizeToTray = enabled;
    }

    public void SetMaxDownloadSpeed(long bytesPerSecond)
    {
        Settings.MaxDownloadSpeedBytesPerSecond = bytesPerSecond;
    }

    public void SetParallelDownloads(int count)
    {
        Settings.ParallelDownloads = Math.Clamp(count, 1, 8);
    }

    public void SetGameLanguage(int languageCode)
    {
        Settings.GameLanguage = Math.Clamp(languageCode, 0, 7);
    }
}