using Launcher.Infrastructure.Auth;
using Launcher.Infrastructure.Settings;

namespace Launcher.Tests.Infrastructure;

public sealed class CredentialStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ArcaneCredentialTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task LoadMigratesLegacyCredentialsToArcanePath()
    {
        var paths = new FakeAppDataPathProvider(_root);
        var protector = new FakeProtector();
        Directory.CreateDirectory(paths.LegacyLauncherFolder);
        await File.WriteAllBytesAsync(
            Path.Combine(paths.LegacyLauncherFolder, ".credentials"),
            protector.Protect("""{"Username":"erwann","Password":"secret"}"""u8.ToArray()));

        var store = new CredentialStore(paths, protector);

        var credentials = await store.LoadAsync(CancellationToken.None);

        Assert.NotNull(credentials);
        Assert.Equal("erwann", credentials.Username);
        Assert.True(File.Exists(Path.Combine(paths.ArcaneLauncherFolder, ".credentials")));
    }

    [Fact]
    public async Task ClearThrowsWhenCanceledAndKeepsArcaneCredentials()
    {
        var paths = new FakeAppDataPathProvider(_root);
        Directory.CreateDirectory(paths.ArcaneLauncherFolder);
        var credentialsPath = Path.Combine(paths.ArcaneLauncherFolder, ".credentials");
        await File.WriteAllBytesAsync(credentialsPath, """{"Username":"erwann","Password":"secret"}"""u8.ToArray());
        using var cancellationTokenSource = new CancellationTokenSource();
        await cancellationTokenSource.CancelAsync();
        var store = new CredentialStore(paths, new FakeProtector());

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => store.ClearAsync(cancellationTokenSource.Token));

        Assert.True(File.Exists(credentialsPath));
    }

    [Fact]
    public async Task ClearRemovesLegacyCredentialsSoTheyCannotBeMigratedBack()
    {
        var paths = new FakeAppDataPathProvider(_root);
        var protector = new FakeProtector();
        Directory.CreateDirectory(paths.LegacyLauncherFolder);
        var legacyCredentialsPath = Path.Combine(paths.LegacyLauncherFolder, ".credentials");
        await File.WriteAllBytesAsync(
            legacyCredentialsPath,
            protector.Protect("""{"Username":"legacy","Password":"secret"}"""u8.ToArray()));
        var store = new CredentialStore(paths, protector);

        await store.ClearAsync(CancellationToken.None);
        var credentials = await store.LoadAsync(CancellationToken.None);

        Assert.Null(credentials);
        Assert.False(File.Exists(legacyCredentialsPath));
        Assert.False(File.Exists(Path.Combine(paths.ArcaneLauncherFolder, ".credentials")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private sealed class FakeProtector : IProtectedDataProtector
    {
        public byte[] Protect(byte[] plainBytes) => plainBytes;
        public byte[] Unprotect(byte[] protectedBytes) => protectedBytes;
    }

    private sealed class FakeAppDataPathProvider : IAppDataPathProvider
    {
        public FakeAppDataPathProvider(string root)
        {
            ArcaneLauncherFolder = Path.Combine(root, "Arcane", "Launcher");
            LegacyLauncherFolder = Path.Combine(root, "MythicTale", "Launcher");
        }

        public string ArcaneLauncherFolder { get; }
        public string LegacyLauncherFolder { get; }
    }
}
