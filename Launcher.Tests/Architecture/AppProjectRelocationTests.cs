namespace Launcher.Tests.Architecture;

public sealed class AppProjectRelocationTests
{
    [Fact]
    public void SolutionUsesLauncherAppProject()
    {
        var root = FindRepositoryRoot();
        var solution = File.ReadAllText(Path.Combine(root, "Launcher.sln"));

        Assert.Contains(@"Launcher.App\Launcher.App.csproj", solution);
        Assert.DoesNotContain(@"Launcher\Launcher.csproj", solution);
        Assert.True(Directory.Exists(Path.Combine(root, "Launcher.App")));
        Assert.False(Directory.Exists(Path.Combine(root, "Launcher")));
    }

    [Fact]
    public void AppProjectDoesNotCompileLegacyLayerCopies()
    {
        var root = FindRepositoryRoot();
        var appProject = Path.Combine(root, "Launcher.App", "Launcher.App.csproj");
        var projectText = File.ReadAllText(appProject);

        Assert.DoesNotContain("EmbeddedResource Include=\"Resources\\Localization\\*.json\"", projectText);
        Assert.DoesNotContain("Content Include=\"social_links.json\"", projectText);

        foreach (var legacyFolder in new[] { "Models", "Services", "ViewModels" })
        {
            Assert.False(
                Directory.Exists(Path.Combine(root, "Launcher.App", legacyFolder)),
                $"Legacy app folder should not exist: {legacyFolder}");
        }
    }

    [Fact]
    public void AppSourceUsesLayeredNamespaces()
    {
        var root = FindRepositoryRoot();
        var appRoot = Path.Combine(root, "Launcher.App");
        var sourceFiles = Directory.GetFiles(appRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));

        foreach (var file in sourceFiles)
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
    public void PresentationViewModelsRouteWorkflowsThroughUseCases()
    {
        var root = FindRepositoryRoot();
        var presentationRoot = Path.Combine(root, "Launcher.Presentation", "ViewModels");
        var homeViewModel = File.ReadAllText(Path.Combine(presentationRoot, "HomeViewModel.cs"));
        var settingsViewModel = File.ReadAllText(Path.Combine(presentationRoot, "SettingsViewModel.cs"));
        var mainViewModel = File.ReadAllText(Path.Combine(presentationRoot, "MainViewModel.cs"));

        Assert.DoesNotContain("INewsService", homeViewModel);
        Assert.DoesNotContain("ISettingsRepository", homeViewModel);
        Assert.DoesNotContain("_newsService", homeViewModel);
        Assert.DoesNotContain("_settingsRepository", homeViewModel);
        Assert.DoesNotContain("ISettingsRepository", settingsViewModel);
        Assert.DoesNotContain("VerifyIntegrityAsync", settingsViewModel);
        Assert.DoesNotContain("RepairGameAsync", settingsViewModel);
        Assert.DoesNotContain("ISettingsRepository", mainViewModel);
        Assert.DoesNotContain("CheckForUpdatesAsync", mainViewModel);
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
