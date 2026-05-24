namespace Launcher.Tests.App;

public sealed class InstallerScriptTests
{
    [Fact]
    public void InnoSetupScriptInstallsPayloadAndConfiguresLauncherPath()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "installer", "ArcaneInstaller.iss"));

        Assert.Contains(@"Source: ""{#PayloadDir}\*""", script);
        Assert.Contains("--configure-install-path", script);
        Assert.Contains("windowsdesktop-runtime-8.0.27-win-x64.exe", script);
        Assert.Contains("/install /quiet /norestart", script);
        Assert.Contains("DiskSpanning=yes", script);
        Assert.Contains(@"Name: ""{app}""; Permissions: users-modify", script);
        Assert.DoesNotContain("runasoriginaluser", script);
        Assert.Contains("ArchitecturesAllowed=x64compatible", script);
        Assert.Contains("RegGetValueNames", script);
        Assert.DoesNotContain("powershell", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("upx", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildInstallerScriptPreparesCleanPayloadAndDownloadsRuntimeFromMicrosoft()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tools", "build-installer.ps1"));

        Assert.Contains("prepare-installer-payload.ps1", script);
        Assert.Contains("windowsdesktop-runtime-8.0.27-win-x64.exe", script);
        Assert.Contains("https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/8.0.27/windowsdesktop-runtime-8.0.27-win-x64.exe", script);
        Assert.Contains("\"build\"", script);
        Assert.Contains("& dotnet @buildArgs", script);
        Assert.Contains("-p:SkipObfuscation=true", script);
        Assert.Contains(@"$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", script);
        Assert.Contains("Reset-Directory -Path $outputDir", script);
        Assert.Contains("Refusing to reset a drive root", script);
        Assert.Contains("No code-signing certificate was supplied", script);
        Assert.Contains("iscc", script);
    }

    [Fact]
    public void PayloadPreparationScriptExcludesLocalAndLauncherLegacyArtifacts()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tools", "prepare-installer-payload.ps1"));

        Assert.Contains("NostaleEU.ini", script);
        Assert.Contains("Launcher.*", script);
        Assert.Contains(".bak", script);
        Assert.Contains(".log", script);
        Assert.Contains(".log.prev", script);
        Assert.Contains("$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath", script);
    }

    [Fact]
    public void ProgramHandlesInstallerPathConfigurationBeforeStartingWpf()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Program.cs"));
        var configureIndex = source.IndexOf("ConfigureInstallPathUseCase.TryReadInstallPathArgument(args", StringComparison.Ordinal);
        var wpfStartupIndex = source.IndexOf("VelopackApp.Build().Run()", StringComparison.Ordinal);

        Assert.True(configureIndex >= 0);
        Assert.True(wpfStartupIndex > configureIndex);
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
