using System.Windows;
using System.Windows.Controls;
using Launcher.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using PasswordBox = Wpf.Ui.Controls.PasswordBox;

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

        // Restore password from saved credentials if available
        if (!string.IsNullOrEmpty(ViewModel.Password)) PasswordBox.Password = ViewModel.Password;
    }

    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox passwordBox) ViewModel.Password = passwordBox.Password;
    }
}