namespace Launcher.Tests.App;

public sealed class UploadToB2ScriptTests
{
    [Fact]
    public void UploadScriptRemovesOldB2VersionsAfterSuccessfulSync()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tools", "upload-to-b2.ps1"));

        Assert.Contains("Remove-OldB2FileVersions", script);
        Assert.Contains("list-object-versions", script);
        Assert.Contains("delete-objects", script);
        Assert.Contains("IsLatest", script);
        Assert.Contains("Quiet = $true", script);
        Assert.Contains("while ($true)", script);
        Assert.Contains("deleteResult.Errors", script);
        Assert.Contains("if (-not $DryRun)", script);
    }

    [Fact]
    public void UploadScriptRemovesLatestB2DeleteMarkersAfterVersionCleanup()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tools", "upload-to-b2.ps1"));

        Assert.Contains("Remove-B2DeleteMarkers", script);
        Assert.Contains("Cleaning B2 delete markers", script);
        Assert.Contains("DeleteMarkers | Where-Object { $_.IsLatest }", script);
        Assert.Contains("Delete marker cleanup did not converge", script);
        Assert.Contains("B2 reported a delete-marker response error", script);
        Assert.Contains("Remove-B2DeleteMarkers -BucketName $BucketName -Endpoint $Endpoint", script);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Launcher.sln")))
                return directory.FullName;

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find repository root.");
    }
}
