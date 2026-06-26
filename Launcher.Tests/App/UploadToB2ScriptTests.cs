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
        Assert.Contains("DeleteMarkers | Where-Object { $null -ne $_ -and $_.IsLatest }", script);
        Assert.Contains("Delete marker cleanup did not converge", script);
        Assert.Contains("B2 reported a delete-marker response error", script);
        Assert.Contains("Remove-B2DeleteMarkers -BucketName $BucketName -Endpoint $Endpoint", script);
    }

    [Fact]
    public void UploadScriptSkipsMalformedB2DeleteTargets()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tools", "upload-to-b2.ps1"));

        Assert.Contains("New-B2DeleteTarget", script);
        Assert.Contains("[string]::IsNullOrWhiteSpace($key)", script);
        Assert.Contains("[string]::IsNullOrWhiteSpace($versionId)", script);
        Assert.Contains("Where-Object { $null -ne $_ -and -not $_.IsLatest }", script);
        Assert.Contains("Where-Object { $null -ne $_ -and $_.IsLatest }", script);
    }

    [Fact]
    public void UploadScriptIgnoresEmptyB2DeleteErrorResponses()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tools", "upload-to-b2.ps1"));

        Assert.Contains("@($deleteResult.Errors | Where-Object { $null -ne $_ })", script);
        Assert.Contains("$deleteErrors.Count -gt 0", script);
        Assert.Contains("$firstError = $deleteErrors[0]", script);
    }

    [Fact]
    public void UploadScriptPublishesManifestAtRootAndClientPaths()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tools", "upload-to-b2.ps1"));

        Assert.Contains("Publish-ManifestObjects", script);
        Assert.Contains("\"manifest.json\", \"client/manifest.json\"", script);
        Assert.Contains("--content-type", script);
        Assert.Contains("application/json", script);
        Assert.Contains("--cache-control", script);
        Assert.Contains("no-cache, no-store, must-revalidate", script);
    }

    [Fact]
    public void UploadScriptPreservesCdnOnlyInstallerDuringClientSync()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tools", "upload-to-b2.ps1"));

        Assert.Contains("\"s3://$BucketName/client/\"", script);
        Assert.Contains("--delete", script);
        Assert.Contains("\"ArcaneSetup.exe\"", script);
    }

    [Fact]
    public void UploadScriptPreservesLauncherCdnAssetsDuringClientSync()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tools", "upload-to-b2.ps1"));

        Assert.Contains("\"s3://$BucketName/client/\"", script);
        Assert.Contains("--delete", script);
        Assert.Contains("\"launcher/*\"", script);
    }

    [Fact]
    public void UploadScriptFailsWhenManifestReferencesFilesMissingFromCleanStage()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tools", "upload-to-b2.ps1"));

        Assert.Contains("Assert-ManifestFilesAreStaged", script);
        Assert.Contains("Manifest references files that are not present in the clean upload stage", script);
        Assert.Contains("Assert-ManifestFilesAreStaged -ManifestPath $manifestPath -StagePath $stage.Path", script);
    }

    [Fact]
    public void UploadScriptRejectsPartialDataFolderManifests()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tools", "upload-to-b2.ps1"));

        Assert.Contains("Assert-FullClientManifest", script);
        Assert.Contains("Manifest does not look like the full Arcane client", script);
        Assert.Contains("Arcane.exe", script);
        Assert.Contains("libcef.dll", script);
        Assert.Contains("NostaleData/NSipData.NOS", script);
        Assert.Contains("Assert-FullClientManifest -ManifestPath $manifestPath", script);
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
