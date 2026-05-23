using System.Windows;
using System.Windows.Controls;
using Launcher.App.Core;
using Launcher.Application.Abstractions;
using Launcher.Presentation.ViewModels;

namespace Launcher.App.Views.Pages;

public partial class HomePage : Page
{
    private readonly ISocialLinksService _socialLinksService;

    public HomePage(HomeViewModel viewModel, ISocialLinksService socialLinksService)
    {
        ViewModel = viewModel;
        _socialLinksService = socialLinksService;
        DataContext = ViewModel;

        InitializeComponent();

        Loaded += OnLoaded;
    }

    public HomeViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.InitializeAsync();
    }

    private void FacebookButton_Click(object sender, RoutedEventArgs e)
    {
        ExternalLinkHelper.Open(_socialLinksService.FacebookUrl);
    }

    private void TwitchButton_Click(object sender, RoutedEventArgs e)
    {
        ExternalLinkHelper.Open(_socialLinksService.TwitchUrl);
    }

    private void DiscordButton_Click(object sender, RoutedEventArgs e)
    {
        ExternalLinkHelper.Open(_socialLinksService.DiscordUrl);
    }
}
