using System.Diagnostics;
using Launcher.Application.Abstractions;
using Velopack;
using Velopack.Sources;

namespace Launcher.Infrastructure.Updates;

/// <summary>
///     Service for managing launcher self-updates using Velopack.
/// </summary>
public class LauncherUpdateService : ILauncherUpdateService
{
    // Served by the arcane-client-cdn worker from B2 client/launcher/releases; the previous
    // host (cdn.arcane.to) no longer resolves, which left self-update silently dead.
    private const string UpdateUrl = "https://cdn.arcanegn.com/launcher/releases";
    private readonly UpdateManager _updateManager;
    private UpdateInfo? _updateInfo;

    public LauncherUpdateService()
    {
        // Configure UpdateManager with the releases server URL
        var source = new SimpleWebSource(UpdateUrl);
        _updateManager = new UpdateManager(source);
    }

    public event EventHandler<string>? UpdateAvailable;
    public event EventHandler? UpdateDownloaded;

    public string? CurrentVersion => _updateManager.CurrentVersion?.ToString();
    public string? LatestVersion => _updateInfo?.TargetFullRelease?.Version?.ToString();
    public bool IsUpdateAvailable => _updateInfo != null;

    public async Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _updateInfo = await _updateManager.CheckForUpdatesAsync();

            if (_updateInfo != null)
            {
                UpdateAvailable?.Invoke(this, LatestVersion ?? "Unknown");
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LauncherUpdateService] Update check failed: {ex.Message}");
            return false;
        }
    }

    public async Task DownloadUpdateAsync(
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (_updateInfo == null)
            return;

        await _updateManager.DownloadUpdatesAsync(
            _updateInfo,
            p => progress?.Report(p));

        UpdateDownloaded?.Invoke(this, EventArgs.Empty);
    }

    public void ApplyUpdateAndRestart()
    {
        if (_updateInfo == null)
            return;

        _updateManager.ApplyUpdatesAndRestart(_updateInfo);
    }
}
