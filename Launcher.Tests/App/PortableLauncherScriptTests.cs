namespace Launcher.Tests.App;

public sealed class PortableLauncherScriptTests
{
    [Fact]
    public void PublishPortableLauncherScriptBuildsFrameworkDependentSingleFilePackage()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tools", "publish-portable-launcher.ps1"));

        Assert.Contains("\"publish\"", script);
        Assert.Contains("--self-contained", script);
        Assert.Contains("\"false\"", script);
        Assert.Contains("win-x64", script);
        Assert.Contains("-p:SelfContained=false", script);
        Assert.Contains("PublishSingleFile=true", script);
        Assert.Contains("EnableCompressionInSingleFile=false", script);
        Assert.Contains("IncludeNativeLibrariesForSelfExtract=false", script);
        Assert.Contains("PublishTrimmed=false", script);
        Assert.Contains("PublishReadyToRun=false", script);
        Assert.DoesNotContain("-p:SelfContained=true", script);
        Assert.DoesNotContain("PublishSingleFile=false", script);
        Assert.DoesNotContain("EnableCompressionInSingleFile=true", script);
        Assert.DoesNotContain("IncludeNativeLibrariesForSelfExtract=true", script);
        Assert.Contains("-p:SkipObfuscation=true", script);
        Assert.Contains("Copy-Item -Path", script);
        Assert.Contains("Compress-Archive -Path", script);
        Assert.Contains("Compress-Archive", script);
        Assert.Contains(@"[string]$PackageName = ""ArcaneLauncherPortable""", script);
        Assert.Contains(@"$PackageName-$RuntimeIdentifier.zip", script);
        Assert.DoesNotContain("windowsdesktop-runtime", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Inno", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AppProjectDisablesSingleFileCompressionAndSelfExtractByDefault()
    {
        var project = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Launcher.App.csproj"));

        Assert.Contains("<PublishSingleFile>false</PublishSingleFile>", project);
        Assert.Contains("<IncludeNativeLibrariesForSelfExtract>false</IncludeNativeLibrariesForSelfExtract>", project);
        Assert.DoesNotContain("<EnableCompressionInSingleFile>true</EnableCompressionInSingleFile>", project);
        Assert.DoesNotContain("<IncludeNativeLibrariesForSelfExtract>true</IncludeNativeLibrariesForSelfExtract>", project);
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
