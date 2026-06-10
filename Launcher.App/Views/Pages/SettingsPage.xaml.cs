using System.Windows.Controls;
using Launcher.Presentation.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Launcher.App.Views.Pages;

public partial class SettingsPage : Page
{
    public SettingsPage()
    {
        ViewModel = App.Services.GetRequiredService<SettingsViewModel>();
        DataContext = ViewModel;

        InitializeComponent();

        Loaded += async (_, _) => await ViewModel.InitializeAsync();
    }

    public SettingsViewModel ViewModel { get; }
}