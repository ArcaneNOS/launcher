namespace Launcher.Tests.Auth;

public sealed class LoginWindowSocialXamlTests
{
    [Fact]
    public void LoginWindowOnlyShowsDiscordSocialButton()
    {
        var xaml = RepositoryFiles.Read("src/Launcher.App/Auth/LoginWindow.xaml");
        var codeBehind = RepositoryFiles.Read("src/Launcher.App/Auth/LoginWindow.xaml.cs");

        Assert.Contains("DiscordButton_Click", xaml);
        Assert.Contains("/images/login/discord.png", xaml);
        Assert.DoesNotContain("FacebookButton_Click", xaml);
        Assert.DoesNotContain("TwitchButton_Click", xaml);
        Assert.DoesNotContain("/images/login/facebook.png", xaml);
        Assert.DoesNotContain("/images/login/twitch.png", xaml);
        Assert.DoesNotContain("FacebookButton_Click", codeBehind);
        Assert.DoesNotContain("TwitchButton_Click", codeBehind);
    }
}
