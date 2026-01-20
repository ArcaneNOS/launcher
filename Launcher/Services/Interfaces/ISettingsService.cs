using Launcher.Models;

namespace Launcher.Services.Interfaces;

public interface ISettingsService
{
    LauncherSettings Settings { get; }

    Task LoadAsync();
    Task SaveAsync();

    void SetInstallPath(string path);
    void SetTheme(LauncherTheme theme);
    void SetAutoUpdate(bool enabled);
    void SetMinimizeToTray(bool enabled);
    void SetMaxDownloadSpeed(long bytesPerSecond);
    void SetParallelDownloads(int count);
    void SetGameLanguage(int languageCode);
}