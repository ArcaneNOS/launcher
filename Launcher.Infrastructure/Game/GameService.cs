using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Domain;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;
using Launcher.Domain.Manifests;
using Launcher.Domain.Settings;
using Launcher.Infrastructure.Downloads;
using Launcher.Infrastructure.Gameforge;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Launcher.Infrastructure.Game;

/// <summary>
///     Service for managing game installation, updates, repairs, and launching.
/// </summary>
public class GameService : IGameService
{
    private const string ClientConfigFileName = "Config.dat";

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
        var stateAtStart = GameInfo.State;
        try
        {
            var settings = await _settingsRepository.LoadAsync(cancellationToken);
            NormalizeInstallPath(settings);
            _currentInstallPath = settings.InstallPath;
            GameInfo.InstallPath = settings.InstallPath;
            stateAtStart = GameInfo.State;

            if (IsGameFileOperationInProgress())
            {
                _logger.LogInformation("Skipping game update check while a game file operation is already active.");
                return false;
            }

            if (!settings.GameUpdatesEnabled)
            {
                ClearGameError();
                SetGameState(GameState.Ready, "game updates disabled during update check");
                return false;
            }

            _remoteManifest = await _cloudStorage.GetManifestAsync(cancellationToken);
            if (_remoteManifest == null)
            {
                if (ShouldSkipStaleUpdateCheckResult(stateAtStart))
                    return false;

                SetGameError("Update check failed: CDN manifest response was empty.");
                return false;
            }

            if (ShouldSkipStaleUpdateCheckResult(stateAtStart))
                return false;

            ClearGameError();
            GameInfo.LatestVersion = _remoteManifest.Version;

            var localManifestPath = Path.Combine(GameInfo.InstallPath, "manifest.json");
            if (File.Exists(localManifestPath))
            {
                var localJson = await File.ReadAllTextAsync(localManifestPath, cancellationToken);
                var localManifest = JsonSerializer.Deserialize<GameManifest>(localJson);

                var installPath = GameInfo.InstallPath;
                var remoteManifest = _remoteManifest;
                var installedVersion = localManifest?.Version ?? string.Empty;
                var hasChangedFiles = installedVersion == GameInfo.LatestVersion &&
                                      await HasMissingSizeOrCriticalHashChangedFilesAsync(
                                          installPath,
                                          remoteManifest,
                                          cancellationToken);

                if (ShouldSkipStaleUpdateCheckResult(stateAtStart))
                    return false;

                GameInfo.InstalledVersion = installedVersion;
                SetGameState(
                    GameInfo.InstalledVersion != GameInfo.LatestVersion || hasChangedFiles
                        ? GameState.UpdateAvailable
                        : GameState.Ready,
                    "update check completed with local manifest");
            }
            else
            {
                if (ShouldSkipStaleUpdateCheckResult(stateAtStart))
                    return false;

                SetGameState(GameState.NotInstalled, "update check found no local manifest");
            }

            return GameInfo.State == GameState.UpdateAvailable;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (ShouldSkipStaleUpdateCheckResult(stateAtStart))
                return false;

            SetGameError($"Update check failed: {DescribeException(ex)}", ex);
            return false;
        }
    }

    private bool ShouldSkipStaleUpdateCheckResult(GameState stateAtStart)
    {
        if (IsGameFileOperationInProgress())
        {
            _logger.LogInformation("Discarding stale game update check result because a game file operation is active.");
            return true;
        }

        if (GameInfo.State == stateAtStart)
            return false;

        _logger.LogInformation(
            "Discarding stale game update check result because game state changed from {StartState} to {CurrentState}.",
            stateAtStart,
            GameInfo.State);
        return true;
    }

    private bool IsGameFileOperationInProgress()
    {
        return _downloadService.IsDownloading ||
               GameInfo.State is GameState.Downloading or GameState.Installing or GameState.Repairing;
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
            SetGameState(GameState.Ready, "game updates disabled during install");
            return;
        }

        _currentInstallPath = settings.InstallPath;
        GameInfo.InstallPath = settings.InstallPath;
        ClearGameError();
        SetGameState(GameState.Downloading, "install/update started");

        var remoteManifest = await RefreshRemoteManifestForDownloadAsync(cancellationToken);

        await _downloadService.StartDownloadAsync(
            remoteManifest,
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
        var manifest = _remoteManifest;

        // Hashing every installed file is CPU- and I/O-heavy; without Task.Run the whole sweep
        // (including SHA-256 work) runs on the caller's context — the UI thread when invoked
        // from a ViewModel. Progress is reported only on whole-percent changes so subscribers
        // are not flooded with per-file updates.
        var allValid = await Task.Run(async () =>
        {
            var totalFiles = manifest.Files.Count;
            var verifiedFiles = 0;
            var lastReportedPercent = -1;
            var valid = true;

            foreach (var file in manifest.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var localPath = GameInstallFiles.Resolve(installPath, file.Path);

                if (IsClientConfigFile(file.Path) && File.Exists(localPath))
                {
                    verifiedFiles++;
                    var configPercent = (int)((double)verifiedFiles / totalFiles * 100);
                    if (configPercent != lastReportedPercent)
                    {
                        lastReportedPercent = configPercent;
                        progress?.Report(configPercent);
                    }

                    continue;
                }

                if (!File.Exists(localPath))
                {
                    valid = false;
                    continue;
                }

                if (!TryGetLocalLength(localPath, out var localLength) || localLength != file.Size)
                {
                    valid = false;
                }
                else if (IsTrustworthyHash(file.Hash) &&
                         !(await ComputeFileSha256Async(localPath, cancellationToken))
                             .Equals(file.Hash, StringComparison.OrdinalIgnoreCase))
                {
                    // Right size but wrong contents (e.g. an interrupted download left zero-filled holes).
                    // The game client reads such a file as a corrupt archive and crashes with EOutOfMemory.
                    // Delete it so the subsequent repair re-downloads it instead of skipping it on size.
                    valid = false;
                    _logger.LogWarning("Integrity check: {Path} is corrupt (hash mismatch); deleting for re-download", file.Path);
                    TryDeleteFile(localPath);
                }

                verifiedFiles++;
                var percent = (int)((double)verifiedFiles / totalFiles * 100);
                if (percent != lastReportedPercent)
                {
                    lastReportedPercent = percent;
                    progress?.Report(percent);
                }
            }

            return valid;
        }, CancellationToken.None);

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
        SetGameState(GameState.Repairing, "repair started");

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
                    executableName,
                    lifetimePipeName);

                gameProcess = await launcherEmulator.LaunchAsync();
            }
            else
            {
                var processStartInfo = new ProcessStartInfo
                {
                    FileName = exePath,
#if LOCALHOST
                    Arguments = ArcaneProduct.DefaultGameLaunchArgument,
#else
                    Arguments = settings.GameUpdatesEnabled ? ArcaneProduct.DefaultGameLaunchArgument : string.Empty,
#endif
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
            GameInfo.LastPlayed = DateTime.Now;
            SetGameState(GameState.Running, "game process launched");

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
        GameInfo.InstalledVersion = string.Empty;
        SetGameState(GameState.NotInstalled, "game uninstalled");
    }

    private void OnDownloadCompleted(object? sender, string path)
    {
        _ = FinishDownloadAsync(path);
    }

    /// <summary>
    ///     Persists the local manifest off the calling thread before flipping to Ready.
    ///     DownloadCompleted is raised on the UI thread, and serializing a manifest with
    ///     per-chunk hashes is megabytes of JSON — writing it inline froze the UI at 100%.
    /// </summary>
    private async Task FinishDownloadAsync(string path)
    {
        try
        {
            await Task.Run(() => SaveLocalManifest(path));
        }
        catch (Exception ex)
        {
            SetGameError($"Saving the local manifest failed: {DescribeException(ex)}", ex);
            return;
        }

        ClearGameError();
        GameInfo.InstalledVersion = _remoteManifest?.Version ?? string.Empty;
        SetGameState(GameState.Ready, "download completed");
    }

    private void OnDownloadFailed(object? sender, Exception ex)
    {
        SetGameError($"Download failed: {DescribeException(ex)}", ex);
    }

    private void SetGameError(string message, Exception? exception = null)
    {
        GameInfo.LastErrorMessage = message;
        GameInfo.LastErrorDetails = exception?.ToString() ?? message;
        if (exception is null)
            _logger.LogError("{Message}", message);
        else
            _logger.LogError(exception, "{Message}", message);
        SetGameState(GameState.Error, message);
    }

    private void SetGameState(GameState state, string reason)
    {
        var previousState = GameInfo.State;
        GameInfo.State = state;
        _logger.LogInformation(
            "Game state changed from {PreviousState} to {CurrentState}: {Reason}",
            previousState,
            state,
            reason);
        GameStateChanged?.Invoke(this, GameInfo.State);
    }

    private void ClearGameError()
    {
        GameInfo.LastErrorMessage = string.Empty;
        GameInfo.LastErrorDetails = string.Empty;
    }

    private async Task<GameManifest> RefreshRemoteManifestForDownloadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var manifest = await _cloudStorage.GetManifestAsync(cancellationToken);
            if (manifest == null)
                throw new InvalidOperationException("CDN manifest response was empty.");

            _remoteManifest = manifest;
            GameInfo.LatestVersion = manifest.Version;
            return manifest;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            SetGameError($"Unable to fetch manifest: {DescribeException(ex)}", ex);
            throw;
        }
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
        using var stream = File.Create(manifestPath);
        JsonSerializer.Serialize(stream, _remoteManifest);
    }

    private static async Task<bool> HasMissingSizeOrCriticalHashChangedFilesAsync(
        string installPath,
        GameManifest manifest,
        CancellationToken cancellationToken)
    {
        foreach (var file in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var localPath = GameInstallFiles.Resolve(installPath, file.Path);
            if (IsClientConfigFile(file.Path) && File.Exists(localPath))
                continue;

            if (!TryGetLocalLength(localPath, out var localLength))
                return true;

            if (localLength != file.Size)
                return true;

            if (RequiresContentValidation(file.Path) && IsTrustworthyHash(file.Hash) &&
                !(await ComputeFileSha256Async(localPath, cancellationToken))
                .Equals(file.Hash, StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(localPath);
                return true;
            }
        }

        return false;
    }

    private static bool IsClientConfigFile(string relativePath)
    {
        return relativePath.Replace('\\', '/').Equals(ClientConfigFileName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTrustworthyHash(string? hash)
    {
        return !string.IsNullOrEmpty(hash) &&
               hash.Length == 64 &&
               hash.All(Uri.IsHexDigit);
    }

    private static async Task<string> ComputeFileSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 1024 * 1024,
            useAsync: true);
        using var sha = SHA256.Create();
        var buffer = new byte[1024 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
            sha.TransformBlock(buffer, 0, read, null, 0);
        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static bool TryGetLocalLength(string localPath, out long localLength)
    {
        localLength = 0;
        if (!File.Exists(localPath))
            return false;

        try
        {
            localLength = new FileInfo(localPath).Length;
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void NormalizeInstallPath(LauncherSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.InstallPath))
            settings.InstallPath = ArcaneProduct.DefaultGameInstallPath;
    }

    private static string ResolveGameExecutableName(LauncherSettings settings)
    {
#if LOCALHOST
        // Localhost build keeps updates disabled (no CDN) but still launches the real,
        // IP-patched loader rather than a separate localhost.exe.
        return ArcaneProduct.DefaultGameExecutableName;
#else
        return settings.GameUpdatesEnabled
            ? ArcaneProduct.DefaultGameExecutableName
            : ArcaneProduct.LocalGameExecutableName;
#endif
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
        if (IsGameFileOperationInProgress())
        {
            _logger.LogInformation(
                "Preserving game state {State} after client lifetime closed because a game file operation is active.",
                GameInfo.State);
            GameStateChanged?.Invoke(this, GameInfo.State);
            return;
        }

        SetGameState(
            RunningInstanceCount > 0 ? GameState.Running : GameState.Ready,
            "client lifetime closed");
    }

    private static bool RequiresContentValidation(string relativePath)
    {
        return relativePath.Replace('\\', '/') switch
        {
            var path when path.Equals("Arcane.exe", StringComparison.OrdinalIgnoreCase) => true,
            var path when path.Equals("EWSF.EWS", StringComparison.OrdinalIgnoreCase) => true,
            var path when path.Equals("arcane_sdk_dll.dll", StringComparison.OrdinalIgnoreCase) => true,
            var path when path.Equals("arcane-sdk-host.exe", StringComparison.OrdinalIgnoreCase) => true,
            var path when path.Equals("arcane-crash-reporter.exe", StringComparison.OrdinalIgnoreCase) => true,
            _ => false
        };
    }

    private sealed record GameProcessRegistration(Process Process, EventHandler ExitedHandler);
}
