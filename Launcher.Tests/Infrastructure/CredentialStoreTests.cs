using Launcher.Application.Auth;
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
        Assert.True(File.Exists(Path.Combine(paths.ArcaneLauncherFolder, ".accounts")));
        Assert.False(File.Exists(Path.Combine(paths.LegacyLauncherFolder, ".credentials")));
    }

    [Fact]
    public async Task LoadAllMigratesLegacyCredentialsToAccountList()
    {
        var paths = new FakeAppDataPathProvider(_root);
        var protector = new FakeProtector();
        Directory.CreateDirectory(paths.LegacyLauncherFolder);
        await File.WriteAllBytesAsync(
            Path.Combine(paths.LegacyLauncherFolder, ".credentials"),
            protector.Protect("""{"Username":"erwann","Password":"secret"}"""u8.ToArray()));
        var store = new CredentialStore(paths, protector);

        var accounts = await store.LoadAllAsync(CancellationToken.None);

        var account = Assert.Single(accounts);
        Assert.Equal("erwann", account.Username);
        Assert.Equal("erwann", account.DisplayName);
        Assert.Equal("username:erwann", account.AccountId);
        Assert.True(File.Exists(Path.Combine(paths.ArcaneLauncherFolder, ".accounts")));
    }

    [Fact]
    public async Task SaveAccountUpsertsMultipleAccounts()
    {
        var paths = new FakeAppDataPathProvider(_root);
        var store = new CredentialStore(paths, new FakeProtector());

        await store.SaveAsync(
            new SavedCredentials("account:1", "first", "secret-1", "First", 1),
            true,
            CancellationToken.None);
        await store.SaveAsync(
            new SavedCredentials("account:2", "second", "secret-2", "Second", 2),
            true,
            CancellationToken.None);

        var accounts = await store.LoadAllAsync(CancellationToken.None);
        var second = await store.LoadAsync("account:2", CancellationToken.None);

        Assert.Equal(["account:1", "account:2"], accounts.Select(account => account.AccountId).ToArray());
        Assert.NotNull(second);
        Assert.Equal("second", second.Username);
        Assert.Equal("secret-2", second.Password);
        Assert.Equal("Second", second.DisplayName);
    }

    [Fact]
    public async Task RemoveAccountDeletesOnlySelectedAccount()
    {
        var paths = new FakeAppDataPathProvider(_root);
        var store = new CredentialStore(paths, new FakeProtector());
        await store.SaveAsync(
            new SavedCredentials("account:1", "first", "secret-1", "First", 1),
            true,
            CancellationToken.None);
        await store.SaveAsync(
            new SavedCredentials("account:2", "second", "secret-2", "Second", 2),
            true,
            CancellationToken.None);

        await store.RemoveAsync("account:1", CancellationToken.None);

        var accounts = await store.LoadAllAsync(CancellationToken.None);
        var account = Assert.Single(accounts);
        Assert.Equal("account:2", account.AccountId);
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

    [Fact]
    public async Task ConcurrentSavesPreserveEveryAccountAcrossRestart()
    {
        var paths = new FakeAppDataPathProvider(_root);
        var store = new CredentialStore(paths, new FakeProtector());
        var accounts = Enumerable.Range(1, 16)
            .Select(id => new SavedCredentials($"account:{id}", $"player{id}", "fixture", $"Player {id}", id)).ToArray();
        await Task.WhenAll(accounts.Select(a => store.SaveAsync(a, true, CancellationToken.None)));

        var reloaded = await new CredentialStore(paths, new FakeProtector()).LoadAllAsync(CancellationToken.None);
        Assert.Equal(accounts.OrderBy(a => a.AccountId), reloaded.OrderBy(a => a.AccountId));
        Assert.False(File.Exists(Path.Combine(paths.ArcaneLauncherFolder, ".credentials")));
    }

    [Fact]
    public async Task ForgettingLastAccountPreventsLegacyReimport()
    {
        var paths = new FakeAppDataPathProvider(_root);
        Directory.CreateDirectory(paths.ArcaneLauncherFolder);
        await File.WriteAllTextAsync(Path.Combine(paths.ArcaneLauncherFolder, ".credentials"),
            """{"Username":"player","Password":"fixture"}""");
        var store = new CredentialStore(paths, new FakeProtector());
        await store.RemoveAsync("username:player", CancellationToken.None);

        Assert.False(store.HasSavedCredentials);
        Assert.Empty(await new CredentialStore(paths, new FakeProtector()).LoadAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ReadFailurePreservesTheExistingVault()
    {
        var paths = new FakeAppDataPathProvider(_root);
        Directory.CreateDirectory(paths.ArcaneLauncherFolder);
        var vault = Path.Combine(paths.ArcaneLauncherFolder, ".accounts");
        await File.WriteAllTextAsync(vault, "damaged");
        var store = new CredentialStore(paths, new FakeProtector());

        Assert.Empty(await store.LoadAllAsync(CancellationToken.None));
        Assert.Equal("damaged", await File.ReadAllTextAsync(vault));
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
