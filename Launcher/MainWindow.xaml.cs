using System.Windows;
using System.Windows.Input;
using Launcher.Models;
using Launcher.Services.Interfaces;
using Launcher.ViewModels;
using Launcher.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui;
using Wpf.Ui.Controls;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace Launcher;

public partial class MainWindow : FluentWindow
{
    private readonly IContentDialogService _contentDialogService;
    private readonly IGameService _gameService;
    private readonly ISettingsService _settingsService;
    private readonly Forms.NotifyIcon _trayIcon;
    private bool _isShuttingDown;

    private readonly ISnackbarService _snackbarService;

    public MainWindow(
        MainViewModel viewModel,
        IGameService gameService,
        ISettingsService settingsService,
        ISnackbarService snackbarService,
        IContentDialogService contentDialogService)
    {
        ViewModel = viewModel;
        DataContext = ViewModel;

        _gameService = gameService;
        _settingsService = settingsService;
        _snackbarService = snackbarService;
        _contentDialogService = contentDialogService;

        InitializeComponent();

        _snackbarService.SetSnackbarPresenter(SnackbarPresenter);
        _contentDialogService.SetDialogHost(RootContentDialog);

        // Navigate to home page on startup
        Loaded += OnLoaded;
        Closing += OnClosing;
        StateChanged += OnStateChanged;

        _trayIcon = new Forms.NotifyIcon
        {
            Text = "MythicTale Launcher",
            Icon = Drawing.SystemIcons.Application,
            Visible = false
        };

        var trayMenu = new Forms.ContextMenuStrip();
        trayMenu.Items.Add("Open Launcher", null, (_, _) => RestoreFromTray());
        trayMenu.Items.Add("Exit", null, (_, _) => TryExitFromTray());
        _trayIcon.ContextMenuStrip = trayMenu;
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
    }

    public MainViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        RootFrame.Content = App.Services.GetRequiredService<HomePage>();

        // Initialize main ViewModel
        await ViewModel.InitializeCommand.ExecuteAsync(null);
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized)
            return;

        if (_settingsService.Settings.MinimizeToTray || IsGameRunning())
        {
            HideToTray();
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_isShuttingDown)
            return;

        if (IsGameRunning())
        {
            e.Cancel = true;
            System.Windows.MessageBox.Show(
                "Close the game before closing the launcher.",
                "Launcher",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return;
        }

        _trayIcon.Visible = false;
        _trayIcon.Dispose();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void RootFrame_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private bool IsGameRunning() => _gameService.GameInfo.State == GameState.Running;

    private void HideToTray()
    {
        ShowInTaskbar = false;
        _trayIcon.Visible = true;
        Hide();
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        ShowInTaskbar = true;
        Activate();
        _trayIcon.Visible = false;
    }

    private void TryExitFromTray()
    {
        if (IsGameRunning())
        {
            System.Windows.MessageBox.Show(
                "Close the game before exiting the launcher.",
                "Launcher",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return;
        }

        _isShuttingDown = true;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        Close();
    }
}
