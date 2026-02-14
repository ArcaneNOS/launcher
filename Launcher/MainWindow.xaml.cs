using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Effects;
using Launcher.Core;
using Launcher.Models;
using Launcher.Services.Interfaces;
using Launcher.ViewModels;
using Launcher.Views.Pages;
using Launcher.Views.Windows;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui;
using Wpf.Ui.Controls;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace Launcher;

public class SettingsPageItem
{
    public string Title { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
}


public partial class MainWindow : Window
{
    private readonly IContentDialogService _contentDialogService;
    private readonly IAuthService _authService;
    private readonly IGameService _gameService;
    private readonly IHeartbeatService _heartbeatService;
    private readonly ISocialLinksService _socialLinksService;
    private readonly ISettingsService _settingsService;
    private readonly IConfigDatSettingsService _configDatSettingsService;
    private readonly GeneralSettingsOverlayViewModel _generalSettingsOverlayViewModel = new();
    private readonly Forms.NotifyIcon _trayIcon;
    private readonly BlurEffect _settingsBlurEffect = new() { Radius = 10 };
    private bool _isShuttingDown;

    public List<SettingsPageItem> SettingsPages { get; } = new()
    {
        new() { Title = "General", Id = "General" },
        new() { Title = "User Settings", Id = "User" },
        new() { Title = "Download", Id = "Download" },
        new() { Title = "Notification", Id = "Notification" }
    };

    private readonly ISnackbarService _snackbarService;

    public MainWindow(
        MainViewModel viewModel,
        IAuthService authService,
        IGameService gameService,
        IHeartbeatService heartbeatService,
        ISocialLinksService socialLinksService,
        ISettingsService settingsService,
        IConfigDatSettingsService configDatSettingsService,
        ISnackbarService snackbarService,
        IContentDialogService contentDialogService)
    {
        ViewModel = viewModel;
        DataContext = ViewModel;

        _authService = authService;
        _gameService = gameService;
        _heartbeatService = heartbeatService;
        _socialLinksService = socialLinksService;
        _settingsService = settingsService;
        _configDatSettingsService = configDatSettingsService;
        _snackbarService = snackbarService;
        _contentDialogService = contentDialogService;

        InitializeComponent();
        GeneralSettingsContent.DataContext = _generalSettingsOverlayViewModel;

        _snackbarService.SetSnackbarPresenter(SnackbarPresenter);
        _contentDialogService.SetDialogHost(RootContentDialog);

        // Navigate to home page on startup
        Loaded += OnLoaded;
        ContentRendered += OnContentRendered;
        Closing += OnClosing;
        StateChanged += OnStateChanged;
        PreviewKeyDown += OnPreviewKeyDown;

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
        AccountUsernameText.Text = ResolveAccountDisplayName();

        RootFrame.Content = App.Services.GetRequiredService<HomePage>();

        // Initialize main ViewModel
        await ViewModel.InitializeCommand.ExecuteAsync(null);
    }

    private void OnContentRendered(object? sender, EventArgs e)
    {
        Opacity = 1;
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

    private void AccountButton_Click(object sender, RoutedEventArgs e)
    {
        AccountArrowRotate.Angle = AccountButton.IsChecked == true ? 180 : 0;
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var installPath = _settingsService.Settings.InstallPath;
        if (!_configDatSettingsService.TryLoad(installPath, _settingsService.Settings, out var loadError))
        {
            System.Windows.MessageBox.Show(
                $"Unable to load game settings from Config.dat.\n{loadError}",
                "Settings",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return;
        }

        _generalSettingsOverlayViewModel.LoadFrom(_settingsService.Settings);
        SetSettingsOverlayVisible(true);
    }

    private void SettingsCloseButton_Click(object sender, RoutedEventArgs e)
    {
        SetSettingsOverlayVisible(false);
    }

    private void SettingsBackdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender))
            return;

        SetSettingsOverlayVisible(false);
    }

    private async void SettingsSaveButton_Click(object sender, RoutedEventArgs e)
    {
        _generalSettingsOverlayViewModel.ApplyTo(_settingsService.Settings);

        var installPath = _settingsService.Settings.InstallPath;
        if (!_configDatSettingsService.TrySave(installPath, _settingsService.Settings, out var saveError))
        {
            System.Windows.MessageBox.Show(
                $"Unable to save game settings to Config.dat.\n{saveError}",
                "Settings",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return;
        }

        await _settingsService.SaveAsync();
    }

    private async void SettingsDefaultButton_Click(object sender, RoutedEventArgs e)
    {
        _generalSettingsOverlayViewModel.ResetToDefaults();
        _generalSettingsOverlayViewModel.ApplyTo(_settingsService.Settings);

        var installPath = _settingsService.Settings.InstallPath;
        if (!_configDatSettingsService.TrySave(installPath, _settingsService.Settings, out var saveError))
        {
            System.Windows.MessageBox.Show(
                $"Unable to save default settings to Config.dat.\n{saveError}",
                "Settings",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return;
        }

        await _settingsService.SaveAsync();
    }

    private void LogoutButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsGameRunning())
        {
            System.Windows.MessageBox.Show(
                "Close the game before logging out.",
                "Launcher",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return;
        }

        _heartbeatService.Stop();
        _authService.Logout();

        if (RootFrame.Content is HomePage homePage)
        {
            homePage.ViewModel.IsLoggedIn = false;
            homePage.ViewModel.LoggedInUsername = string.Empty;
        }

        AccountUsernameText.Text = ResolveAccountDisplayName();
        AccountButton.IsChecked = false;
        AccountArrowRotate.Angle = 0;

        // During logout we hide the main window so login is the only visible window.
        Hide();
        ShowInTaskbar = false;

        var loginWindow = App.Services.GetRequiredService<LoginWindow>();
        loginWindow.SuppressAutoLogin = true;
        var isAuthenticated = loginWindow.ShowDialog() == true;

        if (!isAuthenticated)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _isShuttingDown = true;
            Close();
            return;
        }

        AccountUsernameText.Text = ResolveAccountDisplayName();
        Show();
        Activate();
        ShowInTaskbar = true;

        if (!string.IsNullOrWhiteSpace(_authService.CurrentToken))
        {
            _heartbeatService.Start(_authService.CurrentToken);
        }

        if (RootFrame.Content is HomePage reloggedHomePage)
        {
            reloggedHomePage.ViewModel.IsLoggedIn = true;
            reloggedHomePage.ViewModel.LoggedInUsername = _authService.CurrentUsername ?? string.Empty;
        }
    }

    private void WebsiteButton_Click(object sender, RoutedEventArgs e)
    {
        ExternalLinkHelper.Open(_socialLinksService.WebsiteUrl);
    }

    private void ScreenSizeComboBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox comboBox || e.OriginalSource is not DependencyObject source)
            return;

        if (comboBox.Template.FindName("PART_Popup", comboBox) is System.Windows.Controls.Primitives.Popup popup &&
            popup.Child is DependencyObject popupRoot &&
            IsDescendantOf(source, popupRoot))
        {
            return;
        }

        comboBox.IsDropDownOpen = !comboBox.IsDropDownOpen;
        e.Handled = true;
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Escape || SettingsOverlay.Visibility != Visibility.Visible)
            return;

        SetSettingsOverlayVisible(false);
        e.Handled = true;
    }

    private string ResolveAccountDisplayName()
    {
        if (!string.IsNullOrWhiteSpace(_authService.CurrentUsername))
            return _authService.CurrentUsername.Trim();

        if (!string.IsNullOrWhiteSpace(_settingsService.Settings.LastUsername))
            return _settingsService.Settings.LastUsername.Trim();

        return "Account";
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

    private void SetSettingsOverlayVisible(bool visible)
    {
        SettingsOverlay.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        LauncherContentLayer.Effect = visible ? _settingsBlurEffect : null;
    }

    private void SettingsList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ListBox listBox || listBox.SelectedItem is not SettingsPageItem selectedItem)
            return;

        // Hide all content sections
        if (GeneralSettingsContent != null) GeneralSettingsContent.Visibility = Visibility.Collapsed;

        // Show selected section
        switch (selectedItem.Id)
        {
            case "General":
                if (GeneralSettingsContent != null) GeneralSettingsContent.Visibility = Visibility.Visible;
                if (SettingsTitleText != null) SettingsTitleText.Text = "General";
                break;
            case "User":
            case "Download":
            case "Notification":
                if (SettingsTitleText != null) SettingsTitleText.Text = selectedItem.Title;
                break;
        }
    }

    private static bool IsDescendantOf(DependencyObject child, DependencyObject parent)
    {
        var current = child;
        while (current != null)
        {
            if (ReferenceEquals(current, parent))
                return true;

            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }

        return false;
    }

}
