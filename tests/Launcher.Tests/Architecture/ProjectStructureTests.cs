namespace Launcher.Tests.Architecture;

public sealed class ProjectStructureTests
{
    [Fact]
    public void SolutionIncludesRuntimeTestsAndBuildTools()
    {
        var solution = RepositoryFiles.Read("Launcher.sln");
        string[] projectPaths =
        [
            "src/Launcher.App/Launcher.App.csproj",
            "src/Launcher.Updater/Launcher.Updater.csproj",
            "tests/Launcher.Tests/Launcher.Tests.csproj",
            "tools/Launcher.Obfuscator/Launcher.Obfuscator.csproj"
        ];

        foreach (var path in projectPaths)
        {
            Assert.True(File.Exists(RepositoryFiles.PathOf(path)), $"Missing project {path}");
            Assert.Contains(path.Replace('/', '\\'), solution);
        }

        Assert.DoesNotContain(@"Launcher\Launcher.csproj", solution);
        Assert.False(Directory.Exists(RepositoryFiles.PathOf("Launcher")));
    }

    [Fact]
    public void AppProjectDoesNotCompileLegacyLayerCopies()
    {
        var projectText = RepositoryFiles.Read("src/Launcher.App/Launcher.App.csproj");

        Assert.DoesNotContain("EmbeddedResource Include=\"Resources\\Localization\\*.json\"", projectText);
        Assert.DoesNotContain("Content Include=\"social_links.json\"", projectText);

        foreach (var legacyFolder in new[] { "Models", "Services", "ViewModels" })
        {
            Assert.False(
                Directory.Exists(Path.Combine(RepositoryFiles.PathOf("src/Launcher.App"), legacyFolder)),
                $"Legacy app folder should not exist: {legacyFolder}");
        }
    }

    [Fact]
    public void AppSourceUsesLayeredNamespaces()
    {
        foreach (var file in SourceFiles("src/Launcher.App"))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("using Launcher.Services", text);
            Assert.DoesNotContain("using Launcher.ViewModels", text);
            Assert.DoesNotContain("using Launcher.Models", text);
            Assert.DoesNotContain("namespace Launcher.Views", text);
            Assert.DoesNotContain("namespace Launcher.Core", text);
        }
    }

    [Fact]
    public void PresentationViewModelsDoNotDependOnInfrastructureImplementations()
    {
        foreach (var file in SourceFiles("src/Launcher.Presentation"))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("Launcher.Infrastructure", text);
            Assert.DoesNotContain("new BackblazeCloudStorage", text);
            Assert.DoesNotContain("new LauncherUpdateService", text);
            Assert.DoesNotContain("new GameforgeLauncherEmulator", text);
        }
    }

    [Fact]
    public void RuntimeProjectsEmitArcaneNamedArtifacts()
    {
        var expectedAssemblyNames = new Dictionary<string, string>
        {
            ["src/Launcher.App/Launcher.App.csproj"] = "Arcane.App",
            ["src/Launcher.Application/Launcher.Application.csproj"] = "Arcane.Application",
            ["src/Launcher.Domain/Launcher.Domain.csproj"] = "Arcane.Domain",
            ["src/Launcher.Infrastructure/Launcher.Infrastructure.csproj"] = "Arcane.Infrastructure",
            ["src/Launcher.Presentation/Launcher.Presentation.csproj"] = "Arcane.Presentation",
            ["src/Launcher.Updater/Launcher.Updater.csproj"] = "Arcane.Updater"
        };

        foreach (var (projectPath, assemblyName) in expectedAssemblyNames)
        {
            var projectText = RepositoryFiles.Read(projectPath);

            Assert.Contains($"<AssemblyName>{assemblyName}</AssemblyName>", projectText);
        }
    }

    private static IEnumerable<string> SourceFiles(string project)
    {
        var root = RepositoryFiles.PathOf(project);
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var parts = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar);
            if (!parts.Contains("obj", StringComparer.OrdinalIgnoreCase) && !parts.Contains("bin", StringComparer.OrdinalIgnoreCase))
                yield return file;
        }
    }
}
