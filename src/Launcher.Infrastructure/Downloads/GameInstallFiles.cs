using System.Security.Cryptography;
using Launcher.Domain.Manifests;

namespace Launcher.Infrastructure.Downloads;

internal static class GameInstallFiles
{
    private static readonly char[] InvalidCharacters = Path.GetInvalidFileNameChars();

    private static readonly HashSet<string> IntegrityCriticalFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Arcane.exe",
        "EWSF.EWS",
        "arcane_sdk_dll.dll",
        "arcane-sdk-host.exe",
        "arcane-crash-reporter.exe"
    };

    public static bool IsSha256(string? hash)
    {
        return !string.IsNullOrEmpty(hash) &&
               hash.Length == 64 &&
               hash.All(Uri.IsHexDigit);
    }

    public static bool RequiresContentValidation(string relativePath) =>
        IntegrityCriticalFiles.Contains(relativePath.Replace('\\', '/'));

    public static async Task<bool> MatchesHashAsync(
        string path,
        string expectedHash,
        CancellationToken cancellationToken)
    {
        if (!IsSha256(expectedHash))
            return false;

        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 1024 * 1024,
                useAsync: true);
            var hash = await SHA256.HashDataAsync(stream, cancellationToken);
            return Convert.ToHexString(hash).Equals(expectedHash, StringComparison.OrdinalIgnoreCase);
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

    public static bool TryGetLength(string localPath, out long localLength)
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

    public static void ValidateManifest(GameManifest manifest)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files ?? throw new InvalidDataException("Missing manifest files."))
        {
            if (file is null || file.Size < 0 || !names.Add(Normalize(file.Path)))
                throw new InvalidDataException("Invalid or duplicate manifest file.");
        }
        foreach (var name in names)
        {
            for (var slash = name.IndexOf('/'); slash >= 0; slash = name.IndexOf('/', slash + 1))
                if (names.Contains(name[..slash]))
                    throw new InvalidDataException("A manifest file is also used as a directory.");
        }
    }

    public static string Resolve(string installDirectory, string file)
    {
        var path = Path.GetFullPath(installDirectory);
        foreach (var segment in Normalize(file).Split('/'))
        {
            path = Path.Combine(path, segment);
            RejectLink(path);
        }
        return path;
    }

    public static void RejectLink(string path)
    {
        var attributes = new FileInfo(path).Attributes;
        if (attributes != (FileAttributes)(-1) && (attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("A manifest file resolves through a filesystem link.");
    }

    private static string Normalize(string file)
    {
        if (string.IsNullOrWhiteSpace(file))
            throw new InvalidDataException("Missing manifest file name.");
        var normalized = file.Replace('\\', '/');
        foreach (var segment in normalized.Split('/'))
        {
            if (segment.Length == 0 || segment.EndsWith('.') || segment.EndsWith(' ') ||
                segment.IndexOfAny(InvalidCharacters) >= 0 || IsDeviceName(segment))
                throw new InvalidDataException("Invalid manifest file name.");
        }
        if (normalized.Equals("launcher.config.json", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A game file conflicts with launcher configuration.");
        return normalized;
    }

    private static bool IsDeviceName(string segment)
    {
        var name = segment.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        return name is "CON" or "NUL" or "PRN" or "AUX" or "CONIN$" or "CONOUT$" ||
               (name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) ||
                                     name.StartsWith("LPT", StringComparison.Ordinal)) &&
                "0123456789¹²³".Contains(name[3]));
    }
}
