namespace Launcher.Domain.Manifests;

public static class ManifestDiffer
{
    public static IReadOnlyList<FileEntry> SelectFilesToDownload(
        GameManifest manifest,
        Func<string, string?> localHashByRelativePath)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(localHashByRelativePath);

        var filesToDownload = new List<FileEntry>();
        foreach (var file in manifest.Files)
        {
            var localHash = localHashByRelativePath(file.Path);
            if (localHash == null ||
                !localHash.Equals(file.Hash, StringComparison.OrdinalIgnoreCase))
            {
                filesToDownload.Add(file);
            }
        }

        return filesToDownload;
    }
}
