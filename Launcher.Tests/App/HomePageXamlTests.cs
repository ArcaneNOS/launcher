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

    [Fact]
    public void HomePageShowsStartButtonWhileGameIsRunningForSecondInstance()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml"));

        Assert.Contains("Value=\"{x:Static models:GameState.Running}\"", xaml);
    }

    [Fact]
    public void HomePagePlayButtonStaysVisibleForRepairStates()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml"));
        var playButtonStart = xaml.IndexOf("x:Name=\"PlayButton\"", StringComparison.Ordinal);
        var secondButtonStart = xaml.IndexOf("x:Name=\"SecondAccountButton\"", StringComparison.Ordinal);

        Assert.True(playButtonStart >= 0);
        Assert.True(secondButtonStart > playButtonStart);

        var playButtonXaml = xaml[playButtonStart..secondButtonStart];
        Assert.Contains("Value=\"{x:Static models:GameState.Error}\"", playButtonXaml);
        Assert.Contains("Value=\"{x:Static models:GameState.Repairing}\"", playButtonXaml);
    }

    [Fact]
    public void HomePageRendersHomeErrorMessage()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml"));

        Assert.Contains("x:Name=\"HomeErrorMessage\"", xaml);
        Assert.Contains("Text=\"{Binding ErrorMessage}\"", xaml);
        Assert.Contains("Converter={StaticResource NullToBoolConverter}", xaml);
    }

    [Fact]
    public void HomePageOnlyShowsDiscordSocialButton()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml"));
        var codeBehind = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml.cs"));

        Assert.Contains("DiscordButton_Click", xaml);
        Assert.Contains("/images/launcher/discord_.png", xaml);
        Assert.DoesNotContain("FacebookButton_Click", xaml);
        Assert.DoesNotContain("TwitchButton_Click", xaml);
        Assert.DoesNotContain("/images/launcher/facebook.png", xaml);
        Assert.DoesNotContain("/images/launcher/twitch.png", xaml);
        Assert.DoesNotContain("FacebookButton_Click", codeBehind);
        Assert.DoesNotContain("TwitchButton_Click", codeBehind);
    }

    [Fact]
    public void HomePageKeepsNewsSeparatorFixedBelowNewsImage()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml"));
        var newsTextPanelStart = xaml.IndexOf("x:Name=\"NewsTextPanel\"", StringComparison.Ordinal);
        var separatorStart = xaml.IndexOf("x:Name=\"NewsSeparatorLine\"", StringComparison.Ordinal);

        Assert.True(newsTextPanelStart >= 0);
        var newsTextPanelEnd = xaml.IndexOf("</StackPanel>", newsTextPanelStart, StringComparison.Ordinal);
        Assert.True(newsTextPanelEnd > newsTextPanelStart);
        Assert.True(separatorStart >= 0);
        Assert.True(separatorStart > newsTextPanelEnd);

        var separatorXaml = xaml[separatorStart..xaml.IndexOf("/>", separatorStart, StringComparison.Ordinal)];
        Assert.Contains("Grid.RowSpan=\"2\"", separatorXaml);
        Assert.Contains("VerticalAlignment=\"Top\"", separatorXaml);
        Assert.Contains("Width=\"983\"", separatorXaml);
        Assert.Contains("Margin=\"59,463,0,0\"", separatorXaml);
    }

    [Fact]
    public void HomePageDisplaysNewsImageAtSixteenByNineWithoutStretching()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml"));
        var imageStart = xaml.IndexOf("Source=\"{Binding News.LatestNewsImageUrl}\"", StringComparison.Ordinal);

        Assert.True(imageStart >= 0);

        var imageXaml = xaml[imageStart..xaml.IndexOf("/>", imageStart, StringComparison.Ordinal)];
        Assert.Contains("Stretch=\"UniformToFill\"", imageXaml);
        Assert.Contains("ClipToBounds=\"True\"", xaml);
        Assert.Contains("<RowDefinition Height=\"184\" />", xaml);
    }

    [Fact]
    public void HomePageLoadingOverlayCropsBackgroundFrameSoBorderDoesNotBleedThrough()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml"));
        var overlayStart = xaml.IndexOf("x:Name=\"NewsLoadingOverlay\"", StringComparison.Ordinal);

        Assert.True(overlayStart >= 0, "News loading overlay is missing.");

        var openingTagStart = xaml.LastIndexOf("<Grid", overlayStart, StringComparison.Ordinal);
        var openingTagEnd = xaml.IndexOf(">", overlayStart, StringComparison.Ordinal);
        Assert.True(openingTagStart >= 0);
        Assert.True(openingTagEnd > openingTagStart);

        var openingTag = xaml[openingTagStart..openingTagEnd];
        var overlayEnd = xaml.IndexOf("</Grid>", overlayStart, StringComparison.Ordinal);
        Assert.True(overlayEnd > overlayStart);

        var overlayXaml = xaml[openingTagStart..overlayEnd];

        Assert.Contains("Background=\"#040B1C\"", openingTag);
        Assert.Contains("ClipToBounds=\"True\"", openingTag);
        Assert.Contains("Source=\"/images/launcher/bg_launcher.png\"", overlayXaml);
        Assert.Contains("Margin=\"-14\"", overlayXaml);
        Assert.Contains("Background=\"#66040B1C\"", overlayXaml);
        Assert.Contains("Text=\"Loading news...\"", overlayXaml);
    }

    [Fact]
    public void HomePagePlayButtonUsesAnimatedStartHoverWithoutBlueDownloadHover()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml"));
        var playButtonStart = xaml.IndexOf("x:Name=\"PlayButton\"", StringComparison.Ordinal);
        var secondButtonStart = xaml.IndexOf("x:Name=\"SecondAccountButton\"", StringComparison.Ordinal);

        Assert.True(playButtonStart >= 0);
        Assert.True(secondButtonStart > playButtonStart);

        var playButtonXaml = xaml[playButtonStart..secondButtonStart];
        Assert.Contains("x:Name=\"PlayButtonNormalImage\"", playButtonXaml);
        Assert.Contains("x:Name=\"PlayButtonHoverImage\"", playButtonXaml);
        Assert.Contains("x:Name=\"PlayButtonScale\"", playButtonXaml);
        Assert.Contains("<Trigger Property=\"IsMouseOver\"", playButtonXaml);
        Assert.Contains("Storyboard.TargetName=\"PlayButtonHoverImage\"", playButtonXaml);
        Assert.Contains("Storyboard.TargetName=\"PlayButtonScale\"", playButtonXaml);
        Assert.Contains("Value=\"/images/launcher/start_button_active.png\"", playButtonXaml);
        Assert.DoesNotContain("Value=\"/images/launcher/download_button_active.png\"", playButtonXaml[playButtonXaml.IndexOf("GameState.Ready", StringComparison.Ordinal)..]);
    }

    [Fact]
    public void HomePageShowsExplicitSecondAccountButtonBesidePlay()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml"));
        var codeBehind = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml.cs"));

        Assert.Contains("x:Name=\"HomeActionButtonsPanel\"", xaml);
        Assert.Contains("x:Name=\"PlayButton\"", xaml);
        Assert.Contains("x:Name=\"SecondAccountButton\"", xaml);
        Assert.Contains("Command=\"{Binding SecondAccountCommand}\"", xaml);
        Assert.Contains("Text=\"{Binding SecondAccountButtonText}\"", xaml);
        Assert.Contains("/images/launcher/download_button.png", xaml);
        Assert.DoesNotContain("SecondAccountButton_Click", xaml);
        Assert.DoesNotContain("AddAccountRequested", codeBehind);
    }

    [Fact]
    public void HomePageBindsSecondAccountButtonVisibilityToViewModel()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Pages", "HomePage.xaml"));
        var secondButtonStart = xaml.IndexOf("x:Name=\"SecondAccountButton\"", StringComparison.Ordinal);
        var buttonsEnd = xaml.IndexOf("</StackPanel>", secondButtonStart, StringComparison.Ordinal);

        Assert.True(secondButtonStart >= 0);
        Assert.True(buttonsEnd > secondButtonStart);

        var secondButtonXaml = xaml[secondButtonStart..buttonsEnd];
        Assert.Contains("Visibility=\"{Binding ShowSecondAccountButton, Converter={StaticResource BoolToVisibilityConverter}}\"", secondButtonXaml);
        Assert.DoesNotContain("GameState.Ready", secondButtonXaml);
        Assert.DoesNotContain("GameState.Running", secondButtonXaml);
    }

    [Fact]
    public void SecondAccountPromptUsesLauncherInputAndImageButtons()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Windows", "TextInputDialogWindow.xaml"));
        var codeBehind = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "Views", "Windows", "TextInputDialogWindow.xaml.cs"));

        Assert.Contains("x:Key=\"DialogInputTextBoxStyle\"", xaml);
        Assert.Contains("x:Name=\"PART_ContentHost\"", xaml);
        Assert.Contains("/images/launcher/button_save.png", xaml);
        Assert.Contains("/images/launcher/button_save_active.png", xaml);
        Assert.Contains("/images/launcher/button_default.png", xaml);
        Assert.Contains("/images/launcher/button_default_active.png", xaml);
        Assert.Contains("x:Key=\"DialogCloseButtonStyle\"", xaml);
        Assert.Contains("Angle=\"45\"", xaml);
        Assert.Contains("Angle=\"-45\"", xaml);
        Assert.DoesNotContain("/images/launcher/x.png", xaml);
        Assert.Contains("MouseLeftButtonDown=\"Header_MouseLeftButtonDown\"", xaml);
        Assert.DoesNotContain("MouseLeftButtonDown=\"Root_MouseLeftButtonDown\"", xaml);
        Assert.Contains("IsInsideButton", codeBehind);
        Assert.Contains("public bool Accepted", codeBehind);
        Assert.Contains("Accepted = true;", codeBehind);
        Assert.DoesNotContain("Content=\"x\"", xaml);
        Assert.DoesNotContain("Background=\"#1B86DE\"", xaml);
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
