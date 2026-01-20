using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Launcher.Models;
using Launcher.Services.Gameforge;
using Launcher.Services.Interfaces;

namespace Launcher.Services;

/// <summary>
///     Service for managing game installation, updates, repairs, and launching.
/// </summary>
public class GameService : IGameService
{
    private readonly ICloudStorageService _cloudStorage;
    private readonly IDownloadService _downloadService;
    private readonly IGameforgeLauncherEmulatorFactory _emulatorFactory;
    private readonly ISettingsService _settingsService;

    private Process? _gameProcess;
    private IGameforgeLauncherEmulator? _launcherEmulator;
    private GameManifest? _remoteManifest;

    public GameService(
        ICloudStorageService cloudStorage,
        IDownloadService downloadService,
        ISettingsService settingsService,
        IGameforgeLauncherEmulatorFactory emulatorFactory)
    {
        _cloudStorage = cloudStorage;
        _downloadService = downloadService;
        _settingsService = settingsService;
        _emulatorFactory = emulatorFactory;

        _downloadService.DownloadCompleted += OnDownloadCompleted;
        _downloadService.DownloadFailed += OnDownloadFailed;
    }

    public event EventHandler<GameState>? GameStateChanged;
    public GameInfo GameInfo { get; } = new();

    public async Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _remoteManifest = await _cloudStorage.GetManifestAsync(cancellationToken);
            if (_remoteManifest == null)
                return false;

            GameInfo.LatestVersion = _remoteManifest.Version;
            GameInfo.InstallPath = _settingsService.Settings.InstallPath;

            var localManifestPath = Path.Combine(GameInfo.InstallPath, "manifest.json");
            if (File.Exists(localManifestPath))
            {
                var localJson = await File.ReadAllTextAsync(localManifestPath, cancellationToken);
                var localManifest = JsonSerializer.Deserialize<GameManifest>(localJson);
                GameInfo.InstalledVersion = localManifest?.Version ?? string.Empty;

                GameInfo.State = GameInfo.InstalledVersion != GameInfo.LatestVersion
                    ? GameState.UpdateAvailable
                    : GameState.Ready;
            }
            else
            {
                GameInfo.State = GameState.NotInstalled;
            }

            GameStateChanged?.Invoke(this, GameInfo.State);
            return GameInfo.State == GameState.UpdateAvailable;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[GameService] CheckForUpdates error: {ex.Message}");
            GameInfo.State = GameState.Error;
            GameStateChanged?.Invoke(this, GameInfo.State);
            return false;
        }
    }

    public async Task InstallGameAsync(
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (_remoteManifest == null)
        {
            await CheckForUpdatesAsync(cancellationToken);
            if (_remoteManifest == null)
                throw new InvalidOperationException("Unable to fetch manifest");
        }

        GameInfo.State = GameState.Downloading;
        GameStateChanged?.Invoke(this, GameInfo.State);

        await _downloadService.StartDownloadAsync(
            _remoteManifest,
            _settingsService.Settings.InstallPath,
            cancellationToken);
    }

    public async Task UpdateGameAsync(
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        await InstallGameAsync(progress, cancellationToken);
    }

    public async Task<bool> VerifyIntegrityAsync(
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (_remoteManifest == null)
        {
            await CheckForUpdatesAsync(cancellationToken);
            if (_remoteManifest == null)
                return false;
        }

        var installPath = _settingsService.Settings.InstallPath;
        var totalFiles = _remoteManifest.Files.Count;
        var verifiedFiles = 0;
        var allValid = true;

        foreach (var file in _remoteManifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var localPath = Path.Combine(installPath, file.Path);

            if (!File.Exists(localPath))
            {
                allValid = false;
                continue;
            }

            var localHash = await ComputeFileHashAsync(localPath);
            if (!localHash.Equals(file.Hash, StringComparison.OrdinalIgnoreCase))
                allValid = false;

            verifiedFiles++;
            progress?.Report((double)verifiedFiles / totalFiles * 100);
        }

        if (!allValid)
        {
            GameInfo.State = GameState.Error;
            GameStateChanged?.Invoke(this, GameInfo.State);
        }

        return allValid;
    }

    public async Task RepairGameAsync(
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        GameInfo.State = GameState.Repairing;
        GameStateChanged?.Invoke(this, GameInfo.State);

        await InstallGameAsync(progress, cancellationToken);
    }

    public async Task LaunchGameAsync(string? token = null, string? accountName = null)
    {
        var installPath = _settingsService.Settings.InstallPath;
        var exePath = Path.Combine(installPath, "NostaleClientX.exe");

        if (!File.Exists(exePath))
        {
            GameInfo.State = GameState.Error;
            GameStateChanged?.Invoke(this, GameInfo.State);
            throw new FileNotFoundException("Game executable not found", exePath);
        }

        // Check if game is already running
        var existingProcesses = Process.GetProcessesByName("NostaleClientX");
        if (existingProcesses.Length > 0)
        {
            throw new InvalidOperationException("Game is already running. Please close the existing instance first.");
        }

        if (!string.IsNullOrEmpty(token))
        {
            // Use Gameforge launcher emulation for NoS0577 authentication
            _launcherEmulator?.Dispose();
            _launcherEmulator = _emulatorFactory.Create(
                accountName ?? "Player",
                token,
                installPath,
                _settingsService.Settings.GameLanguage);

            _gameProcess = await _launcherEmulator.LaunchAsync();
        }
        else
        {
            // Launch without authentication
            _gameProcess = Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = "EntwellNostaleClient",
                WorkingDirectory = installPath,
                UseShellExecute = true
            });
        }

        if (_gameProcess != null)
        {
            GameInfo.State = GameState.Running;
            GameInfo.LastPlayed = DateTime.Now;
            GameStateChanged?.Invoke(this, GameInfo.State);

            _gameProcess.EnableRaisingEvents = true;
            _gameProcess.Exited += (_, _) =>
            {
                GameInfo.State = GameState.Ready;
                GameStateChanged?.Invoke(this, GameInfo.State);
                _gameProcess = null;
                _launcherEmulator?.Dispose();
                _launcherEmulator = null;
            };
        }
    }

    public Task UninstallGameAsync()
    {
        var installPath = _settingsService.Settings.InstallPath;

        if (Directory.Exists(installPath))
            Directory.Delete(installPath, true);

        GameInfo.State = GameState.NotInstalled;
        GameInfo.InstalledVersion = string.Empty;
        GameStateChanged?.Invoke(this, GameInfo.State);

        return Task.CompletedTask;
    }

    private void OnDownloadCompleted(object? sender, string path)
    {
        GameInfo.State = GameState.Ready;
        GameInfo.InstalledVersion = _remoteManifest?.Version ?? string.Empty;
        SaveLocalManifest();
        GameStateChanged?.Invoke(this, GameInfo.State);
    }

    private void OnDownloadFailed(object? sender, Exception ex)
    {
        GameInfo.State = GameState.Error;
        GameStateChanged?.Invoke(this, GameInfo.State);
    }

    private void SaveLocalManifest()
    {
        if (_remoteManifest == null) return;

        var manifestPath = Path.Combine(_settingsService.Settings.InstallPath, "manifest.json");
        var json = JsonSerializer.Serialize(_remoteManifest);
        File.WriteAllText(manifestPath, json);
    }

    private static async Task<string> ComputeFileHashAsync(string filePath)
    {
        using var sha256 = SHA256.Create();
        await using var stream = File.OpenRead(filePath);
        var hash = await sha256.ComputeHashAsync(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}