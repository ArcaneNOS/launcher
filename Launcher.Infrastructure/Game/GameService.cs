using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Domain;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;
using Launcher.Domain.Manifests;
using Launcher.Domain.Settings;
using Launcher.Infrastructure.Gameforge;

namespace Launcher.Infrastructure.Game;

/// <summary>
///     Service for managing game installation, updates, repairs, and launching.
/// </summary>
public class GameService : IGameService
{
    private readonly ICloudStorageService _cloudStorage;
    private readonly IDownloadService _downloadService;
    private readonly IGameforgeLauncherEmulatorFactory _emulatorFactory;
    private readonly ISettingsRepository _settingsRepository;

    private string _currentInstallPath = string.Empty;
    private Process? _gameProcess;
    private IGameforgeLauncherEmulator? _launcherEmulator;
    private GameManifest? _remoteManifest;

    public GameService(
        ICloudStorageService cloudStorage,
        IDownloadService downloadService,
        ISettingsRepository settingsRepository,
        IGameforgeLauncherEmulatorFactory emulatorFactory)
    {
        _cloudStorage = cloudStorage;
        _downloadService = downloadService;
        _settingsRepository = settingsRepository;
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
            var settings = await _settingsRepository.LoadAsync(cancellationToken);
            NormalizeInstallPath(settings);
            _currentInstallPath = settings.InstallPath;
            GameInfo.InstallPath = settings.InstallPath;

            if (!settings.GameUpdatesEnabled)
            {
                GameInfo.State = GameState.Ready;
                GameStateChanged?.Invoke(this, GameInfo.State);
                return false;
            }

            _remoteManifest = await _cloudStorage.GetManifestAsync(cancellationToken);
            if (_remoteManifest == null)
                return false;

            GameInfo.LatestVersion = _remoteManifest.Version;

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
        catch (OperationCanceledException)
        {
            throw;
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
        var settings = await _settingsRepository.LoadAsync(cancellationToken);
        NormalizeInstallPath(settings);

        if (!settings.GameUpdatesEnabled)
        {
            _currentInstallPath = settings.InstallPath;
            GameInfo.InstallPath = settings.InstallPath;
            GameInfo.State = GameState.Ready;
            GameStateChanged?.Invoke(this, GameInfo.State);
            return;
        }

        if (_remoteManifest == null)
        {
            await CheckForUpdatesAsync(cancellationToken);
            if (_remoteManifest == null)
                throw new InvalidOperationException("Unable to fetch manifest");
        }

        _currentInstallPath = settings.InstallPath;
        GameInfo.InstallPath = settings.InstallPath;
        GameInfo.State = GameState.Downloading;
        GameStateChanged?.Invoke(this, GameInfo.State);

        await _downloadService.StartDownloadAsync(
            _remoteManifest,
            settings.InstallPath,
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
        var settings = await _settingsRepository.LoadAsync(cancellationToken);
        NormalizeInstallPath(settings);

        if (!settings.GameUpdatesEnabled)
            return true;

        if (_remoteManifest == null)
        {
            await CheckForUpdatesAsync(cancellationToken);
            if (_remoteManifest == null)
                return false;
        }

        var installPath = settings.InstallPath;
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

            var localHash = await ComputeFileHashAsync(localPath, cancellationToken);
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
        var settings = await _settingsRepository.LoadAsync(CancellationToken.None);
        NormalizeInstallPath(settings);
        var installPath = settings.InstallPath;
        var executableName = ResolveGameExecutableName(settings);
        var exePath = Path.Combine(installPath, executableName);

        if (!File.Exists(exePath))
        {
            GameInfo.State = GameState.Error;
            GameStateChanged?.Invoke(this, GameInfo.State);
            throw new FileNotFoundException("Game executable not found", exePath);
        }

        var existingProcesses = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executableName));
        if (existingProcesses.Length > 0)
        {
            throw new InvalidOperationException("Game is already running. Please close the existing instance first.");
        }

        if (!string.IsNullOrEmpty(token))
        {
            _launcherEmulator?.Dispose();
            _launcherEmulator = _emulatorFactory.Create(
                accountName ?? "Player",
                token,
                installPath,
                settings.GameLanguage,
                executableName);

            _gameProcess = await _launcherEmulator.LaunchAsync();
        }
        else
        {
            _gameProcess = Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = settings.GameUpdatesEnabled ? ArcaneProduct.DefaultGameLaunchArgument : string.Empty,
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

    public async Task UninstallGameAsync()
    {
        var settings = await _settingsRepository.LoadAsync(CancellationToken.None);
        var installPath = settings.InstallPath;

        if (Directory.Exists(installPath))
            Directory.Delete(installPath, true);

        GameInfo.State = GameState.NotInstalled;
        GameInfo.InstalledVersion = string.Empty;
        GameStateChanged?.Invoke(this, GameInfo.State);
    }

    private void OnDownloadCompleted(object? sender, string path)
    {
        GameInfo.State = GameState.Ready;
        GameInfo.InstalledVersion = _remoteManifest?.Version ?? string.Empty;
        SaveLocalManifest(path);
        GameStateChanged?.Invoke(this, GameInfo.State);
    }

    private void OnDownloadFailed(object? sender, Exception ex)
    {
        GameInfo.State = GameState.Error;
        GameStateChanged?.Invoke(this, GameInfo.State);
    }

    private void SaveLocalManifest(string? downloadPath = null)
    {
        if (_remoteManifest == null)
            return;

        var installPath = !string.IsNullOrWhiteSpace(downloadPath) ? downloadPath : _currentInstallPath;
        if (string.IsNullOrWhiteSpace(installPath))
            return;

        var manifestPath = Path.Combine(installPath, "manifest.json");
        var json = JsonSerializer.Serialize(_remoteManifest);
        File.WriteAllText(manifestPath, json);
    }

    private static async Task<string> ComputeFileHashAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        using var sha256 = SHA256.Create();
        await using var stream = File.OpenRead(filePath);
        var hash = await sha256.ComputeHashAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void NormalizeInstallPath(LauncherSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.InstallPath))
            settings.InstallPath = ArcaneProduct.DefaultGameInstallPath;
    }

    private static string ResolveGameExecutableName(LauncherSettings settings)
    {
        return settings.GameUpdatesEnabled
            ? ArcaneProduct.DefaultGameExecutableName
            : ArcaneProduct.LocalGameExecutableName;
    }
}
