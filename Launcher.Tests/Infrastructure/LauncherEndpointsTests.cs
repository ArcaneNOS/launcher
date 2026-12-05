using Launcher.Infrastructure.Settings;

namespace Launcher.Tests.Infrastructure;

public sealed class LauncherEndpointsTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("launcher-endpoints-").FullName;

    [Fact]
    public void ReadsDeploymentFileAndPreservesBasePath()
    {
        File.WriteAllText(Path.Combine(_directory, LauncherEndpoints.ConfigurationFile),
            """{"apiBaseUrl":"https://accounts.example.test/backend"}""");
        var endpoints = LauncherEndpoints.Load(_directory, null);
        Assert.Equal("https://accounts.example.test/backend/api/auth/login",
            new Uri(endpoints.ApiBase, "api/auth/login").AbsoluteUri);
    }

    [Fact]
    public void EnvironmentOverrideTakesPrecedenceOverFile()
    {
        File.WriteAllText(Path.Combine(_directory, LauncherEndpoints.ConfigurationFile), "invalid");
        var endpoints = LauncherEndpoints.Load(_directory, "http://127.0.0.1:6000/");
        Assert.Equal(new Uri("http://127.0.0.1:6000/"), endpoints.ApiBase);
    }

    [Theory]
    [InlineData("relative/path")]
    [InlineData("http://accounts.example.test")]
    [InlineData("https://user@accounts.example.test")]
    [InlineData("https://accounts.example.test/?a=b")]
    [InlineData("https://accounts.example.test/#fragment")]
    public void RejectsInvalidBackendBeforeAnyNetworkRequest(string value) =>
        Assert.Throws<InvalidDataException>(() => LauncherEndpoints.Load(_directory, value));

#if !LOCALHOST
    [Fact]
    public void ProductionRequiresAnExplicitBackend() =>
        Assert.Throws<InvalidDataException>(() => LauncherEndpoints.Load(_directory, null));
#endif

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
