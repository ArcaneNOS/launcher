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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Launcher.Infrastructure.Game;

/// <summary>
///     Service for managing game installation, updates, repairs, and launching.
/// </summary>
public class GameService : IGameService
{
    private readonly ICloudStorageService _cloudStorage;
    private readonly IDownloadService _downloadService;
    private readonly IGameforgeLauncherEmulatorFactory _emulatorFactory;
    private readonly IGameClientLifetimeMonitor _clientLifetimeMonitor;
    private readonly ILogger<GameService> _logger;
    private readonly ISettingsRepository _settingsRepository;
    private readonly GameLaunchSessionTracker _launchSessions = new(2);
    private readonly object _emulatorSyncRoot = new();

    private string _currentInstallPath = string.Empty;
    private readonly Dictionary<string, IGameClientLifetimeLease> _clientLifetimeLeases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GameProcessRegistration> _gameProcesses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IGameforgeLauncherEmulator> _launcherEmulators = new(StringComparer.Ordinal);
    private GameManifest? _remoteManifest;

    public GameService(
        ICloudStorageService cloudStorage,
        IDownloadService downloadService,
        ISettingsRepository settingsRepository,
        IGameforgeLauncherEmulatorFactory emulatorFactory,
        IGameClientLifetimeMonitor clientLifetimeMonitor,
        ILogger<GameService>? logger = null)
    {
        _cloudStorage = cloudStorage;
        _downloadService = downloadService;
        _settingsRepository = settingsRepository;
        _emulatorFactory = emulatorFactory;
        _clientLifetimeMonitor = clientLifetimeMonitor;
        _logger = logger ?? NullLogger<GameService>.Instance;

        _downloadService.DownloadCompleted += OnDownloadCompleted;
        _downloadService.DownloadFailed += OnDownloadFailed;
    }

    public event EventHandler<GameState>? GameStateChanged;
    public GameInfo GameInfo { get; } = new();
    public int RunningInstanceCount => _launchSessions.RunningCount;
    public int MaxRunningInstances => _launchSessions.MaxRunningInstances;
    public bool IsAccountRunning(string? accountId) => _launchSessions.IsAccountRunning(accountId);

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
                ClearGameError();
                GameInfo.State = GameState.Ready;
                GameStateChanged?.Invoke(this, GameInfo.State);
                return false;
            }

            _remoteManifest = await _cloudStorage.GetManifestAsync(cancellationToken);
            if (_remoteManifest == null)
            {
                SetGameError("Update check failed: CDN manifest response was empty.");
                return false;
            }

            ClearGameError();
            GameInfo.LatestVersion = _remoteManifest.Version;

            var localManifestPath = Path.Combine(GameInfo.InstallPath, "manifest.json");
            if (File.Exists(localManifestPath))
            {
                var localJson = await File.ReadAllTextAsync(localManifestPath, cancellationToken);
                var localManifest = JsonSerializer.Deserialize<GameManifest>(localJson);
                GameInfo.InstalledVersion = localManifest?.Version ?? string.Empty;

                var hasChangedFiles = GameInfo.InstalledVersion == GameInfo.LatestVersion &&
                                      HasMissingOrSizeChangedFiles(
                                          GameInfo.InstallPath,
                                          _remoteManifest);

                GameInfo.State = GameInfo.InstalledVersion != GameInfo.LatestVersion || hasChangedFiles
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
            SetGameError($"Update check failed: {DescribeException(ex)}", ex);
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
            ClearGameError();
            GameInfo.State = GameState.Ready;
            GameStateChanged?.Invoke(this, GameInfo.State);
            return;
        }

        if (_remoteManifest == null)
        {
            await CheckForUpdatesAsync(cancellationToken);
            if (_remoteManifest == null)
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(GameInfo.LastErrorMessage)
                        ? "Unable to fetch manifest"
                        : GameInfo.LastErrorMessage);
        }

        _currentInstallPath = settings.InstallPath;
        GameInfo.InstallPath = settings.InstallPath;
        ClearGameError();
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
            SetGameError("Integrity check failed: one or more game files are missing or changed.");
        }
        else
        {
            ClearGameError();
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

    public async Task LaunchGameAsync(
        string? token = null,
        string? accountName = null,
        string? accountId = null,
        long? accountNumericId = null)
    {
        var settings = await _settingsRepository.LoadAsync(CancellationToken.None);
        NormalizeInstallPath(settings);
        var installPath = settings.InstallPath;
        var baseExecutableName = ResolveGameExecutableName(settings);
        var baseExePath = Path.Combine(installPath, baseExecutableName);

        if (!File.Exists(baseExePath))
        {
            var exception = new FileNotFoundException("Game executable not found", baseExePath);
            SetGameError($"Launch failed: {DescribeException(exception)}", exception);
            throw exception;
        }

        var lifetimePipeName = _clientLifetimeMonitor.CreatePipeName(accountId);
        if (!_launchSessions.TryRegister(accountId, accountName, lifetimePipeName, out var sessionError))
        {
            throw new InvalidOperationException(sessionError switch
            {
                GameLaunchSessionError.AccountAlreadyRunning => "This account is already running.",
                GameLaunchSessionError.InstanceLimitReached => "The maximum number of running game instances has been reached.",
                _ => "The game cannot be launched right now."
            });
        }

        Process? gameProcess = null;
        IGameforgeLauncherEmulator? launcherEmulator = null;
        IGameClientLifetimeLease? lifetimeLease = null;
        try
        {
            lifetimeLease = _clientLifetimeMonitor.Watch(lifetimePipeName, HandleGameClientLifetimeClosed);
            lock (_emulatorSyncRoot)
            {
                _clientLifetimeLeases[lifetimePipeName] = lifetimeLease;
            }

            var executableName = baseExecutableName;
            var exePath = Path.Combine(installPath, executableName);

            if (!string.IsNullOrEmpty(token))
            {
                launcherEmulator = _emulatorFactory.Create(
                    accountName ?? "Player",
                    token,
                    installPath,
                    settings.GameLanguage,
                    executableName,
                    lifetimePipeName);

                gameProcess = await launcherEmulator.LaunchAsync();
            }
            else
            {
                var processStartInfo = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = settings.GameUpdatesEnabled ? ArcaneProduct.DefaultGameLaunchArgument : string.Empty,
                    WorkingDirectory = installPath,
                    UseShellExecute = false
                };
                if (!string.IsNullOrWhiteSpace(lifetimePipeName))
                    processStartInfo.Environment[GameClientLifetimePipeMonitor.EnvironmentVariableName] = lifetimePipeName;

                gameProcess = Process.Start(processStartInfo);
            }
        }
        catch
        {
            _launchSessions.RemoveAccount(accountId);
            DisposeClientLifetimeLease(lifetimePipeName);
            launcherEmulator?.Dispose();
            throw;
        }

        if (gameProcess != null)
        {
            if (HasProcessExited(gameProcess))
            {
                HandleGameClientLifetimeClosed(lifetimePipeName);
                gameProcess.Dispose();
                return;
            }

            TrackGameProcess(lifetimePipeName, gameProcess);
            if (HasProcessExited(gameProcess) || !_launchSessions.IsPipeRunning(lifetimePipeName))
            {
                HandleGameClientLifetimeClosed(lifetimePipeName);
                return;
            }

            if (launcherEmulator is not null)
            {
                lock (_emulatorSyncRoot)
                {
                    _launcherEmulators[lifetimePipeName] = launcherEmulator;
                }
            }

            ClearGameError();
            GameInfo.State = GameState.Running;
            GameInfo.LastPlayed = DateTime.Now;
            GameStateChanged?.Invoke(this, GameInfo.State);

            return;
        }

        _launchSessions.RemoveAccount(accountId);
        DisposeClientLifetimeLease(lifetimePipeName);
        DisposeGameProcess(lifetimePipeName);
        launcherEmulator?.Dispose();
    }

    public async Task UninstallGameAsync()
    {
        var settings = await _settingsRepository.LoadAsync(CancellationToken.None);
        var installPath = settings.InstallPath;

        if (Directory.Exists(installPath))
            Directory.Delete(installPath, true);

        ClearGameError();
        GameInfo.State = GameState.NotInstalled;
        GameInfo.InstalledVersion = string.Empty;
        GameStateChanged?.Invoke(this, GameInfo.State);
    }

    private void OnDownloadCompleted(object? sender, string path)
    {
        ClearGameError();
        GameInfo.State = GameState.Ready;
        GameInfo.InstalledVersion = _remoteManifest?.Version ?? string.Empty;
        SaveLocalManifest(path);
        GameStateChanged?.Invoke(this, GameInfo.State);
    }

    private void OnDownloadFailed(object? sender, Exception ex)
    {
        SetGameError($"Download failed: {DescribeException(ex)}", ex);
    }

    private void SetGameError(string message, Exception? exception = null)
    {
        GameInfo.LastErrorMessage = message;
        GameInfo.LastErrorDetails = exception?.ToString() ?? message;
        GameInfo.State = GameState.Error;
        if (exception is null)
            _logger.LogError("{Message}", message);
        else
            _logger.LogError(exception, "{Message}", message);
        GameStateChanged?.Invoke(this, GameInfo.State);
    }

    private void ClearGameError()
    {
        GameInfo.LastErrorMessage = string.Empty;
        GameInfo.LastErrorDetails = string.Empty;
    }

    private static string DescribeException(Exception exception)
    {
        return string.IsNullOrWhiteSpace(exception.Message)
            ? exception.GetType().Name
            : exception.Message;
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

    private static bool HasMissingOrSizeChangedFiles(
        string installPath,
        GameManifest manifest)
    {
        foreach (var file in manifest.Files)
        {
            var localPath = Path.Combine(installPath, file.Path);
            if (!File.Exists(localPath))
                return true;

            long localLength;
            try
            {
                localLength = new FileInfo(localPath).Length;
            }
            catch (IOException)
            {
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }

            if (localLength != file.Size)
                return true;
        }

        return false;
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

    private void DisposeEmulator(string pipeName)
    {
        IGameforgeLauncherEmulator? emulator = null;
        lock (_emulatorSyncRoot)
        {
            if (_launcherEmulators.Remove(pipeName, out var found))
                emulator = found;
        }

        emulator?.Dispose();
    }

    private void DisposeClientLifetimeLease(string pipeName)
    {
        IGameClientLifetimeLease? lease = null;
        lock (_emulatorSyncRoot)
        {
            if (_clientLifetimeLeases.Remove(pipeName, out var found))
                lease = found;
        }

        lease?.Dispose();
    }

    private void TrackGameProcess(string pipeName, Process process)
    {
        EventHandler exitedHandler = (_, _) => HandleGameClientLifetimeClosed(pipeName);
        process.EnableRaisingEvents = true;
        process.Exited += exitedHandler;

        lock (_emulatorSyncRoot)
        {
            _gameProcesses[pipeName] = new GameProcessRegistration(process, exitedHandler);
        }
    }

    private void DisposeGameProcess(string pipeName)
    {
        GameProcessRegistration? registration = null;
        lock (_emulatorSyncRoot)
        {
            if (_gameProcesses.Remove(pipeName, out var found))
                registration = found;
        }

        if (registration is null)
            return;

        try
        {
            registration.Process.Exited -= registration.ExitedHandler;
        }
        catch
        {
            // Process handles can become invalid during fast client shutdown.
        }

        registration.Process.Dispose();
    }

    private static bool HasProcessExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch
        {
            return true;
        }
    }

    private void HandleGameClientLifetimeClosed(string pipeName)
    {
        if (!_launchSessions.RemovePipe(pipeName))
            return;

        DisposeClientLifetimeLease(pipeName);
        DisposeEmulator(pipeName);
        DisposeGameProcess(pipeName);
        GameInfo.State = RunningInstanceCount > 0 ? GameState.Running : GameState.Ready;
        GameStateChanged?.Invoke(this, GameInfo.State);
    }

    private sealed record GameProcessRegistration(Process Process, EventHandler ExitedHandler);
}
