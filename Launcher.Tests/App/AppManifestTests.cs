namespace Launcher.Tests.App;

public sealed class AppManifestTests
{
    [Fact]
    public void LauncherRunsAsInvokerInsteadOfRequestingAdministratorElevation()
    {
        var manifest = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "app.manifest"));

        Assert.Contains(@"<requestedExecutionLevel level=""asInvoker"" uiAccess=""false""/>", manifest);
        Assert.DoesNotContain(@"<requestedExecutionLevel level=""requireAdministrator""", manifest);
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
