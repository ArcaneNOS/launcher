using System.Windows;
using System.Windows.Controls;
using Launcher.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Launcher.Views.Pages;

public partial class HomePage : Page
{
    public HomePage()
    {
        ViewModel = App.Services.GetRequiredService<HomeViewModel>();
        DataContext = ViewModel;

        InitializeComponent();

        Loaded += OnLoaded;
    }

    public HomeViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.InitializeAsync();
    }
}
