using System.Windows.Controls;
using Launcher.Presentation.ViewModels;

namespace Launcher.App.Views.Pages;

public partial class SettingsPage : Page
{
    public SettingsPage(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = ViewModel;

        InitializeComponent();

        Loaded += async (_, _) => await ViewModel.InitializeAsync();
    }

    public SettingsViewModel ViewModel { get; }
}