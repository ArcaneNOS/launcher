namespace Launcher.Tests.App;

public sealed class HomePageXamlTests
{
    [Fact]
    public void HomePageBindsDownloadProgressVisibilityToViewModelState()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml"));

        Assert.Contains("x:Name=\"DownloadProgressPanel\"", xaml);
        Assert.Contains("Binding ShowDownloadProgress", xaml);
        Assert.Contains("Value=\"Collapsed\"", xaml);
        Assert.Contains("Value=\"Visible\"", xaml);
    }

    [Fact]
    public void HomePageButtonUsesViewModelPlayButtonText()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml"));

        Assert.Contains("Text=\"{Binding PlayButtonText}\"", xaml);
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
