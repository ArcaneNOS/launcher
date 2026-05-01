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

        Loaded += (_, _) => ViewModel.Initialize();
    }

    public SettingsViewModel ViewModel { get; }
}