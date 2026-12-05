using Launcher.Domain.Manifests;

namespace Launcher.Tests.Downloads;

public sealed class ManifestDifferTests
{
    [Fact]
    public void SelectFilesToDownloadReturnsMissingAndChangedFilesOnly()
    {
        var manifest = new GameManifest
        {
            Files =
            [
                new FileEntry { Path = "same.bin", Hash = "aaa", Size = 10 },
                new FileEntry { Path = "changed.bin", Hash = "bbb", Size = 20 },
                new FileEntry { Path = "missing.bin", Hash = "ccc", Size = 30 }
            ]
        };

        var localHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["same.bin"] = "aaa",
            ["changed.bin"] = "old"
        };

        var files = ManifestDiffer.SelectFilesToDownload(
            manifest,
            path => localHashes.TryGetValue(path, out var hash) ? hash : null);

        Assert.Collection(
            files,
            file => Assert.Equal("changed.bin", file.Path),
            file => Assert.Equal("missing.bin", file.Path));
    }
}
