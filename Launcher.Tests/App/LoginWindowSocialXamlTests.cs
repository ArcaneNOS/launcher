namespace Launcher.Tests.App;

public sealed class LoginWindowSocialXamlTests
{
    [Fact]
    public void LoginWindowOnlyShowsDiscordSocialButton()
    {
        var root = FindRepositoryRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "Launcher.App", "Views", "Windows", "LoginWindow.xaml"));
        var codeBehind = File.ReadAllText(Path.Combine(root, "Launcher.App", "Views", "Windows", "LoginWindow.xaml.cs"));

        Assert.Contains("DiscordButton_Click", xaml);
        Assert.Contains("/images/login/discord.png", xaml);
        Assert.DoesNotContain("FacebookButton_Click", xaml);
        Assert.DoesNotContain("TwitchButton_Click", xaml);
        Assert.DoesNotContain("/images/login/facebook.png", xaml);
        Assert.DoesNotContain("/images/login/twitch.png", xaml);
        Assert.DoesNotContain("FacebookButton_Click", codeBehind);
        Assert.DoesNotContain("TwitchButton_Click", codeBehind);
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
