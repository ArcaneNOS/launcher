using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Launcher.Application.Abstractions;
using Microsoft.Extensions.Logging;

namespace Launcher.Infrastructure.Updates;

/// <summary>
/// Downloads a signed-by-hash launcher release bundle and hands it to the external updater.
/// The external process waits for Arcane.App.exe to exit before replacing any launcher files.
/// </summary>
public sealed class LauncherUpdateService : ILauncherUpdateService
{
    private const string ProductionFeedUrl = "https://cdn.arcanegn.com/launcher/releases/latest.json";
    private const long MaximumPackageSize = 512L * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly ILogger<LauncherUpdateService> _logger;
    private LauncherReleaseFeed? _release;
    private string? _downloadedPackagePath;

    public LauncherUpdateService(
        IHttpClientFactory httpClientFactory,
        ILogger<LauncherUpdateService> logger)
    {
        _httpClient = httpClientFactory.CreateClient();
        _httpClient.Timeout = TimeSpan.FromMinutes(15);
        _logger = logger;
        CurrentVersion = ReadCurrentVersion();
    }

    public event EventHandler<string>? UpdateAvailable;
    public event EventHandler? UpdateDownloaded;

    public string? CurrentVersion { get; }
    public string? LatestVersion => _release?.Version;
    public bool IsUpdateAvailable => _release is not null;

    public async Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _release = null;
            _downloadedPackagePath = null;

            var feedUri = ResolveFeedUri();
            using var request = new HttpRequestMessage(HttpMethod.Get, feedUri);
            request.Headers.CacheControl = new CacheControlHeaderValue
            {
                NoCache = true,
                NoStore = true
            };
            request.Headers.UserAgent.ParseAdd($"ArcaneLauncher/{CurrentVersion ?? "unknown"}");

            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var release = await JsonSerializer.DeserializeAsync<LauncherReleaseFeed>(
                stream,
                JsonOptions,
                cancellationToken);
            ValidateRelease(release, feedUri);

            if (!TryParseVersion(CurrentVersion, out var currentVersion) ||
                !TryParseVersion(release!.Version, out var latestVersion) ||
                latestVersion <= currentVersion)
            {
                return false;
            }

            _release = release;
            _logger.LogInformation(
                "Launcher update available: {CurrentVersion} -> {LatestVersion}",
                CurrentVersion,
                release.Version);
            UpdateAvailable?.Invoke(this, release.Version);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _release = null;
            _downloadedPackagePath = null;
            _logger.LogWarning(ex, "Launcher update check failed");
            return false;
        }
    }

    public async Task DownloadUpdateAsync(
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var release = _release ?? throw new InvalidOperationException("No launcher update is available.");
        var packageUri = ResolvePackageUri(release);
        var updateDirectory = GetUpdateDirectory();
        Directory.CreateDirectory(updateDirectory);

        var finalPath = Path.Combine(
            updateDirectory,
            $"ArcaneLauncher-{release.Version}-win-x64-{release.PackageSha256[..16].ToLowerInvariant()}.zip");
        DeleteStalePackages(updateDirectory, release.Version, finalPath);
        if (await PackageMatchesAsync(finalPath, release, cancellationToken))
        {
            _downloadedPackagePath = finalPath;
            progress?.Report(100);
            UpdateDownloaded?.Invoke(this, EventArgs.Empty);
            return;
        }

        var partialPath = finalPath + ".partial";
        var resumeOffset = File.Exists(partialPath) ? new FileInfo(partialPath).Length : 0;
        if (resumeOffset > release.PackageSize)
        {
            TryDelete(partialPath);
            resumeOffset = 0;
        }
        else if (resumeOffset == release.PackageSize)
        {
            if (await PackageMatchesAsync(partialPath, release, cancellationToken))
            {
                File.Move(partialPath, finalPath, true);
                _downloadedPackagePath = finalPath;
                progress?.Report(100);
                UpdateDownloaded?.Invoke(this, EventArgs.Empty);
                return;
            }

            TryDelete(partialPath);
            resumeOffset = 0;
        }

        for (var requestAttempt = 0; requestAttempt < 2; requestAttempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, packageUri);
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
            request.Headers.UserAgent.ParseAdd($"ArcaneLauncher/{CurrentVersion ?? "unknown"}");
            if (resumeOffset > 0)
                request.Headers.Range = new RangeHeaderValue(resumeOffset, null);

            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (resumeOffset > 0 && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                TryDelete(partialPath);
                resumeOffset = 0;
                continue;
            }

            response.EnsureSuccessStatusCode();
            var responseResumesAtOffset = response.StatusCode == HttpStatusCode.PartialContent &&
                                          response.Content.Headers.ContentRange?.From == resumeOffset;
            if (resumeOffset > 0 && !responseResumesAtOffset)
            {
                TryDelete(partialPath);
                resumeOffset = 0;
            }

            var expectedResponseLength = release.PackageSize - resumeOffset;
            var contentLength = response.Content.Headers.ContentLength;
            if (contentLength.HasValue && contentLength.Value != expectedResponseLength)
            {
                throw new InvalidDataException(
                    $"Launcher package response size mismatch: expected {expectedResponseLength}, server reported {contentLength.Value}.");
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            if (resumeOffset > 0)
                await AppendFileToHashAsync(partialPath, hash, cancellationToken);

            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
            var buffer = new byte[1024 * 1024];
            var downloaded = resumeOffset;
            await using (var output = new FileStream(
                             partialPath,
                             resumeOffset > 0 ? FileMode.Append : FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             1024 * 1024,
                             useAsync: true))
            {
                while (true)
                {
                    var read = await input.ReadAsync(buffer, cancellationToken);
                    if (read == 0)
                        break;

                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    hash.AppendData(buffer, 0, read);
                    downloaded += read;
                    if (downloaded > release.PackageSize)
                        throw new InvalidDataException("Launcher package exceeded its declared size.");

                    progress?.Report(Math.Min(100, downloaded * 100d / release.PackageSize));
                }

                await output.FlushAsync(cancellationToken);
            }

            if (downloaded != release.PackageSize)
            {
                throw new InvalidDataException(
                    $"Launcher package size mismatch: expected {release.PackageSize}, downloaded {downloaded}.");
            }

            var actualHash = Convert.ToHexString(hash.GetHashAndReset());
            if (!actualHash.Equals(release.PackageSha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(partialPath);
                throw new InvalidDataException(
                    $"Launcher package hash mismatch: expected {release.PackageSha256}, got {actualHash}.");
            }

            File.Move(partialPath, finalPath, true);
            _downloadedPackagePath = finalPath;
            progress?.Report(100);
            UpdateDownloaded?.Invoke(this, EventArgs.Empty);
            return;
        }

        throw new InvalidDataException("Launcher package could not be resumed from the CDN.");
    }

    public void ApplyUpdateAndRestart()
    {
        var release = _release ?? throw new InvalidOperationException("No launcher update is available.");
        var packagePath = _downloadedPackagePath;
        if (string.IsNullOrWhiteSpace(packagePath) || !File.Exists(packagePath))
            throw new InvalidOperationException("The launcher update package has not been downloaded.");

        var launcherPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(launcherPath))
            throw new InvalidOperationException("Could not resolve the current launcher path.");

        var installDirectory = Path.GetDirectoryName(launcherPath)
                               ?? throw new InvalidOperationException("Could not resolve the launcher directory.");
        var installedUpdaterPath = Path.Combine(installDirectory, "Arcane.Updater.exe");
        if (!File.Exists(installedUpdaterPath))
            throw new FileNotFoundException("Arcane launcher updater is missing.", installedUpdaterPath);

        var updateDirectory = GetUpdateDirectory();
        Directory.CreateDirectory(updateDirectory);
        var detachedUpdaterPath = Path.Combine(
            updateDirectory,
            $"Arcane.Updater-{release.Version}-{Guid.NewGuid():N}.exe");
        File.Copy(installedUpdaterPath, detachedUpdaterPath, true);

        var startInfo = new ProcessStartInfo
        {
            FileName = detachedUpdaterPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = installDirectory
        };
        startInfo.ArgumentList.Add("--wait-pid");
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("--package");
        startInfo.ArgumentList.Add(packagePath);
        startInfo.ArgumentList.Add("--package-sha256");
        startInfo.ArgumentList.Add(release.PackageSha256);
        startInfo.ArgumentList.Add("--target");
        startInfo.ArgumentList.Add(installDirectory);
        startInfo.ArgumentList.Add("--version");
        startInfo.ArgumentList.Add(release.Version);

        var process = Process.Start(startInfo)
                      ?? throw new InvalidOperationException("Could not start the launcher updater.");
        _logger.LogInformation(
            "Started launcher updater process {ProcessId} for version {Version}",
            process.Id,
            release.Version);

        Environment.Exit(0);
    }

    private static string? ReadCurrentVersion()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            var productVersion = FileVersionInfo.GetVersionInfo(processPath).ProductVersion;
            if (TryParseVersion(productVersion, out var parsed))
                return parsed.ToString(3);
        }

        return typeof(LauncherUpdateService).Assembly.GetName().Version?.ToString(3);
    }

    private static Uri ResolveFeedUri()
    {
        var configured = Environment.GetEnvironmentVariable("ARCANE_LAUNCHER_UPDATE_FEED_URL");
        var uri = new Uri(
            string.IsNullOrWhiteSpace(configured) ? ProductionFeedUrl : configured,
            UriKind.Absolute);
        ValidateRemoteUri(uri);
        return uri;
    }

    private static Uri ResolvePackageUri(LauncherReleaseFeed release)
    {
        var uri = new Uri(release.PackageUrl, UriKind.Absolute);
        ValidateRemoteUri(uri);
        return uri;
    }

    private static void ValidateRemoteUri(Uri uri)
    {
        if (uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return;

        if (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && uri.IsLoopback)
            return;

        throw new InvalidDataException($"Launcher update URL must use HTTPS: {uri}");
    }

    private static void ValidateRelease(LauncherReleaseFeed? release, Uri feedUri)
    {
        if (release is null || !TryParseVersion(release.Version, out _))
            throw new InvalidDataException("Launcher update feed has an invalid version.");
        if (release.PackageSize <= 0 || release.PackageSize > MaximumPackageSize)
            throw new InvalidDataException("Launcher update feed has an invalid package size.");
        if (!IsSha256(release.PackageSha256))
            throw new InvalidDataException("Launcher update feed has an invalid package hash.");

        var packageUri = new Uri(release.PackageUrl, UriKind.Absolute);
        ValidateRemoteUri(packageUri);
        if (!feedUri.IsLoopback && !packageUri.Host.Equals(feedUri.Host, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Launcher update package host does not match the feed host.");
    }

    private static async Task<bool> PackageMatchesAsync(
        string path,
        LauncherReleaseFeed release,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path) || new FileInfo(path).Length != release.PackageSize)
            return false;

        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            1024 * 1024,
            useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).Equals(release.PackageSha256, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task AppendFileToHashAsync(
        string path,
        IncrementalHash hash,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            1024 * 1024,
            useAsync: true);
        var buffer = new byte[1024 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
                return;
            hash.AppendData(buffer, 0, read);
        }
    }

    private static void DeleteStalePackages(string updateDirectory, string version, string currentPackagePath)
    {
        foreach (var path in Directory.EnumerateFiles(
                     updateDirectory,
                     $"ArcaneLauncher-{version}-win-x64-*",
                     SearchOption.TopDirectoryOnly))
        {
            if (!path.Equals(currentPackagePath, StringComparison.OrdinalIgnoreCase) &&
                !path.Equals(currentPackagePath + ".partial", StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(path);
            }
        }
    }

    private static string GetUpdateDirectory()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Arcane",
            "Launcher",
            "updates");
    }

    private static bool TryParseVersion(string? value, out Version version)
    {
        var normalized = value?.Split('+', 2)[0].Split('-', 2)[0];
        return Version.TryParse(normalized, out version!);
    }

    private static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class LauncherReleaseFeed
    {
        [JsonPropertyName("version")]
        public string Version { get; init; } = string.Empty;

        [JsonPropertyName("packageUrl")]
        public string PackageUrl { get; init; } = string.Empty;

        [JsonPropertyName("packageSha256")]
        public string PackageSha256 { get; init; } = string.Empty;

        [JsonPropertyName("packageSize")]
        public long PackageSize { get; init; }
    }
}
