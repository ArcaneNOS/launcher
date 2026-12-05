using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Launcher.Updater.Packages;

internal static class UpdatePackageInstaller
{
    private const string ReleaseManifestName = "launcher-release.json";

    private static void VerifyPackage(string packagePath, string expectedHash)
    {
        if (!File.Exists(packagePath))
            throw new FileNotFoundException("Launcher update package is missing.", packagePath);
        if (!IsSha256(expectedHash))
            throw new InvalidDataException("Expected launcher package hash is invalid.");

        using var stream = File.OpenRead(packagePath);
        var actualHash = Convert.ToHexString(SHA256.HashData(stream));
        if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Launcher update package hash mismatch: {actualHash}.");
    }

    public static void Apply(UpdateOptions options)
    {
        VerifyPackage(options.PackagePath, options.PackageSha256);
        var targetDirectory = Path.GetFullPath(options.TargetDirectory).TrimEnd(Path.DirectorySeparatorChar);
        if (targetDirectory == Path.GetPathRoot(targetDirectory))
            throw new InvalidOperationException("Refusing to update a drive root.");
        Directory.CreateDirectory(targetDirectory);

        var workRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Arcane",
            "Launcher",
            "update-work",
            Guid.NewGuid().ToString("N"));
        var stagingDirectory = Path.Combine(workRoot, "staging");
        var backupDirectory = Path.Combine(workRoot, "backup");
        Directory.CreateDirectory(stagingDirectory);
        Directory.CreateDirectory(backupDirectory);

        var applied = new List<AppliedFile>();
        try
        {
            ExtractSafely(options.PackagePath, stagingDirectory);
            var manifest = ReadAndValidateManifest(stagingDirectory, options.Version);
            VerifyStagedFiles(stagingDirectory, manifest);

            foreach (var file in manifest.Files.OrderBy(file => IsEntryPoint(file.Path, manifest.EntryPoint)))
            {
                var relativePath = NormalizeRelativePath(file.Path);
                var stagedPath = ResolveContainedPath(stagingDirectory, relativePath);
                var targetPath = ResolveContainedPath(targetDirectory, relativePath);
                var backupPath = ResolveContainedPath(backupDirectory, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

                var existed = File.Exists(targetPath);
                if (existed)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
                    File.Copy(targetPath, backupPath, true);
                }

                var replacementPath = targetPath + $".arcane-update-{Guid.NewGuid():N}.new";
                File.Copy(stagedPath, replacementPath, true);
                File.Move(replacementPath, targetPath, true);
                applied.Add(new AppliedFile(targetPath, backupPath, existed));
            }

            foreach (var deletePath in manifest.Delete)
            {
                var relativePath = NormalizeRelativePath(deletePath);
                var targetPath = ResolveContainedPath(targetDirectory, relativePath);
                if (!File.Exists(targetPath))
                    continue;

                var backupPath = ResolveContainedPath(backupDirectory, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
                File.Copy(targetPath, backupPath, true);
                File.Delete(targetPath);
                applied.Add(new AppliedFile(targetPath, backupPath, true));
            }

            var launcherPath = ResolveContainedPath(targetDirectory, NormalizeRelativePath(manifest.EntryPoint));
            var launcher = Process.Start(new ProcessStartInfo
            {
                FileName = launcherPath,
                WorkingDirectory = targetDirectory,
                UseShellExecute = true
            }) ?? throw new InvalidOperationException("Updated launcher could not be restarted.");

            if (launcher.WaitForExit(3_000))
                throw new InvalidOperationException($"Updated launcher exited immediately with code {launcher.ExitCode}.");

            TryDelete(options.PackagePath);
            TryDeleteDirectory(workRoot);
        }
        catch
        {
            RollBack(applied);
            TryDeleteDirectory(stagingDirectory);
            throw;
        }
    }

    private static LauncherReleaseManifest ReadAndValidateManifest(string stagingDirectory, string expectedVersion)
    {
        var path = Path.Combine(stagingDirectory, ReleaseManifestName);
        var manifest = JsonSerializer.Deserialize(
                           File.ReadAllText(path),
                           UpdaterJsonContext.Default.LauncherReleaseManifest)
                       ?? throw new InvalidDataException("Launcher release manifest is empty.");
        if (!manifest.Version.Equals(expectedVersion, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Launcher package version does not match the requested version.");
        if (manifest.Files.Count == 0)
            throw new InvalidDataException("Launcher release manifest has no files.");
        if (!NormalizeRelativePath(manifest.EntryPoint).Equals("Arcane.App.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Launcher release entry point is invalid.");
        return manifest;
    }

    private static void VerifyStagedFiles(string stagingDirectory, LauncherReleaseManifest manifest)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            var relativePath = NormalizeRelativePath(file.Path);
            if (!seen.Add(relativePath))
                throw new InvalidDataException($"Launcher release contains duplicate path {relativePath}.");
            if (file.Size < 0 || !IsSha256(file.Sha256))
                throw new InvalidDataException($"Launcher release metadata is invalid for {relativePath}.");

            var path = ResolveContainedPath(stagingDirectory, relativePath);
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != file.Size)
                throw new InvalidDataException($"Launcher release size mismatch for {relativePath}.");
            using var stream = info.OpenRead();
            var hash = Convert.ToHexString(SHA256.HashData(stream));
            if (!hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Launcher release hash mismatch for {relativePath}.");
        }
    }

    private static void ExtractSafely(string packagePath, string stagingDirectory)
    {
        using var archive = ZipFile.OpenRead(packagePath);
        foreach (var entry in archive.Entries)
        {
            var isDirectory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
            var entryPath = isDirectory ? entry.FullName.TrimEnd('/', '\\') : entry.FullName;
            if (string.IsNullOrWhiteSpace(entryPath))
                continue;

            var relativePath = NormalizeRelativePath(entryPath);
            var targetPath = ResolveContainedPath(stagingDirectory, relativePath);
            if (isDirectory)
            {
                Directory.CreateDirectory(targetPath);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            using var input = entry.Open();
            using var output = new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
        }
    }

    private static void RollBack(IEnumerable<AppliedFile> appliedFiles)
    {
        foreach (var file in appliedFiles.Reverse())
        {
            try
            {
                if (file.Existed && File.Exists(file.BackupPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file.TargetPath)!);
                    File.Copy(file.BackupPath, file.TargetPath, true);
                }
                else
                {
                    TryDelete(file.TargetPath);
                }
            }
            catch (Exception ex)
            {
                UpdateLog.Write($"Rollback failed for {file.TargetPath}: {ex.Message}");
            }
        }
    }

    private static string NormalizeRelativePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path))
            throw new InvalidDataException("Launcher release contains an invalid path.");

        var normalized = path.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        if (normalized.Split(Path.DirectorySeparatorChar).Any(part => part is "" or "." or ".."))
            throw new InvalidDataException($"Launcher release contains an unsafe path: {path}");
        return normalized;
    }

    private static string ResolveContainedPath(string root, string relativePath)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(Path.Combine(fullRoot, relativePath));
        if (!fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Launcher release path escapes the target: {relativePath}");
        return fullPath;
    }

    private static bool IsEntryPoint(string path, string entryPoint) =>
        NormalizeRelativePath(path).Equals(NormalizeRelativePath(entryPoint), StringComparison.OrdinalIgnoreCase);

    private static bool IsSha256(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { Directory.Delete(path, true); } catch { }
    }

    private sealed record AppliedFile(string TargetPath, string BackupPath, bool Existed);
}
