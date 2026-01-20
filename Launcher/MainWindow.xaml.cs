using System.Windows;
using Launcher.ViewModels;
using Launcher.Views.Pages;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace Launcher;

public partial class MainWindow : FluentWindow
{
    private readonly IContentDialogService _contentDialogService;

    private readonly INavigationService _navigationService;
    private readonly ISnackbarService _snackbarService;

    public MainWindow(
        MainViewModel viewModel,
        INavigationService navigationService,
        ISnackbarService snackbarService,
        IContentDialogService contentDialogService)
    {
        ViewModel = viewModel;
        DataContext = ViewModel;

        _navigationService = navigationService;
        _snackbarService = snackbarService;
        _contentDialogService = contentDialogService;

        InitializeComponent();

        // Configure WPF-UI services
        _navigationService.SetNavigationControl(NavigationView);
        _snackbarService.SetSnackbarPresenter(SnackbarPresenter);
        _contentDialogService.SetDialogHost(RootContentDialog);

        // Navigate to home page on startup
        Loaded += OnLoaded;
    }

    public MainViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Navigate to home page
        _navigationService.Navigate(typeof(HomePage));

        // Initialize main ViewModel
        await ViewModel.InitializeCommand.ExecuteAsync(null);
    }
}