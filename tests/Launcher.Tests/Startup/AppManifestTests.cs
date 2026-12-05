namespace Launcher.Tests.Startup;

public sealed class AppManifestTests
{
    [Fact]
    public void LauncherRequiresAdministrator()
    {
        var manifest = RepositoryFiles.Read("src/Launcher.App/app.manifest");

        Assert.Contains(@"<requestedExecutionLevel level=""requireAdministrator"" uiAccess=""false""/>", manifest);
        Assert.DoesNotContain(@"<requestedExecutionLevel level=""asInvoker""", manifest);
    }
}
