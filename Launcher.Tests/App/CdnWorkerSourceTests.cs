namespace Launcher.Tests.App;

public sealed class CdnWorkerSourceTests
{
    [Fact]
    public void GamePayloadResponsesPreventHtmlTransformation()
    {
        var source = ReadWorkerSource();

        Assert.Contains("headers.set(\"Content-Type\", \"application/octet-stream\")", source);
        Assert.Contains("headers.set(\"Content-Disposition\", \"attachment\")", source);
        Assert.Contains("headers.set(\"X-Content-Type-Options\", \"nosniff\")", source);
        Assert.Contains("appendHeaderDirective(headers, \"Cache-Control\", \"no-transform\")", source);
        Assert.Contains(
            "return withHeaders(cached, { \"X-Arcane-Cache\": \"HIT\" }, request.method, key)",
            source);
        Assert.Contains("applyGamePayloadHeaders(headers, key)", source);
    }

    [Fact]
    public void LauncherAndManifestResponsesKeepTheirOriginalContentTypes()
    {
        var source = ReadWorkerSource();

        Assert.Contains("normalized !== `${PREFIX}/manifest.json`", source);
        Assert.Contains("!normalized.startsWith(`${PREFIX}/launcher/`)", source);
    }

    private static string ReadWorkerSource()
    {
        return File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            "tools",
            "arcane-client-cdn-worker.js"));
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
