namespace Launcher.Tests.App;

public sealed class InstallerScriptTests
{
    [Fact]
    public void InnoSetupScriptInstallsPayloadAndConfiguresLauncherPath()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "installer", "ArcaneInstaller.iss"));

        Assert.Contains(@"Source: ""{#PayloadDir}\*""", script);
        Assert.Contains("--configure-install-path", script);
        Assert.DoesNotContain("windowsdesktop-runtime", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/install /quiet /norestart", script);
        Assert.DoesNotContain("DiskSpanning=", script);
        Assert.Contains(@"Name: ""{app}""; Permissions: users-modify", script);
        Assert.Contains("DisableDirPage=no", script);
        Assert.Contains(@"Parameters: ""--configure-install-path """"{app}""""""", script);
        var configureRunLine = script
            .Split(Environment.NewLine)
            .Single(line => line.Contains("--configure-install-path", StringComparison.Ordinal));
        var postInstallLaunchLine = script
            .Split(Environment.NewLine)
            .Single(line => line.Contains(@"Description: ""Launch {#MyAppName}""", StringComparison.Ordinal));

        Assert.Contains("runhidden", configureRunLine);
        Assert.Contains("waituntilterminated", configureRunLine);
        Assert.DoesNotContain("runasoriginaluser", configureRunLine);
        Assert.Contains("postinstall", postInstallLaunchLine);
        Assert.Contains("shellexec", postInstallLaunchLine);
        Assert.Contains("ArchitecturesAllowed=x64compatible", script);
        Assert.DoesNotContain("RegGetValueNames", script);
        Assert.Contains("[InstallDelete]", script);
        Assert.Contains(@"Type: files; Name: ""{app}\Arcane.*.dll*""", script);
        Assert.Contains(@"Type: files; Name: ""{app}\Arcane.App.deps.json""", script);
        Assert.Contains(@"Type: files; Name: ""{app}\Arcane.App.runtimeconfig.json""", script);
        Assert.Contains(@"Type: files; Name: ""{app}\Wpf.Ui*.dll""", script);
        Assert.Contains(@"Type: files; Name: ""{app}\System.dll""", script);
        Assert.Contains(@"Type: files; Name: ""{app}\System.*.dll""", script);
        Assert.Contains(@"Type: files; Name: ""{app}\Microsoft.*.dll""", script);
        Assert.Contains(@"Type: filesandordirs; Name: ""{app}\runtimes""", script);
        Assert.Contains(@"Type: filesandordirs; Name: ""{app}\zh-Hans""", script);
        Assert.Contains(@"Type: files; Name: ""{app}\coreclr.dll""", script);
        Assert.Contains(@"Type: files; Name: ""{app}\hostfxr.dll""", script);
        Assert.Contains(@"Type: files; Name: ""{app}\hostpolicy.dll""", script);
        Assert.Contains("[Code]", script);
        Assert.Contains("PrepareToInstall", script);
        Assert.Contains("taskkill.exe", script);
        Assert.Contains(@"/F /IM ""{#MyAppExeName}"" /T", script);
        Assert.DoesNotContain("powershell", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("upx", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildInstallerScriptPublishesSelfContainedPayloadWithoutRuntimePrerequisite()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tools", "build-installer.ps1"));

        Assert.DoesNotContain("windowsdesktop-runtime", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Invoke-WebRequest", script);
        Assert.Contains("$launcherPublishDir", script);
        Assert.Contains("\"publish\"", script);
        Assert.Contains("& dotnet @publishArgs", script);
        Assert.Contains("-p:SelfContained=true", script);
        Assert.Contains("-p:PublishSingleFile=false", script);
        Assert.Contains("-p:EnableCompressionInSingleFile=false", script);
        Assert.Contains("-p:UseAppHost=true", script);
        Assert.Contains("-p:PublishTrimmed=false", script);
        Assert.Contains("-p:PublishReadyToRun=false", script);
        Assert.Contains("-p:SkipObfuscation=true", script);
        Assert.Contains("Copy-Item -LiteralPath $_.FullName -Destination $payloadDir -Recurse -Force", script);
        Assert.DoesNotContain("prepare-installer-payload.ps1", script);
        Assert.DoesNotContain("Get-ChildItem -LiteralPath $releaseDir", script);
        Assert.Contains(@"$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", script);
        Assert.Contains("Reset-Directory -Path $launcherPublishDir", script);
        Assert.Contains("Reset-Directory -Path $payloadDir", script);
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
