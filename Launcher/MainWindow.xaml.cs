using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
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

public partial class SettingsPageItem : ObservableObject
{
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _id = string.Empty;
}


public partial class MainWindow : Window
{
    private readonly IContentDialogService _contentDialogService;
    private readonly IAuthService _authService;
    private readonly IGameService _gameService;
    private readonly IHeartbeatService _heartbeatService;
    private readonly ILauncherUpdateService _launcherUpdateService;
    private readonly ISocialLinksService _socialLinksService;
    private readonly ISettingsService _settingsService;
    private readonly IConfigDatSettingsService _configDatSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly IReadOnlyList<LauncherLanguageInfo> _availableLauncherLanguages;
    private readonly GeneralSettingsOverlayViewModel _generalSettingsOverlayViewModel = new();
    private readonly Forms.NotifyIcon _trayIcon;
    private readonly Forms.ToolStripMenuItem _trayOpenLauncherMenuItem;
    private readonly Forms.ToolStripMenuItem _trayExitMenuItem;
    private readonly BlurEffect _settingsBlurEffect = new() { Radius = 10 };
    private bool _hasPromptedForLauncherUpdate;
    private bool _isShuttingDown;
    private bool _isLoadingUserSettingsControls;

    public List<SettingsPageItem> SettingsPages { get; } = new()
    {
        new() { Id = "General" },
        new() { Id = "User" }
    };

    private readonly ISnackbarService _snackbarService;

    public MainWindow(
        MainViewModel viewModel,
        IAuthService authService,
        IGameService gameService,
        IHeartbeatService heartbeatService,
        ILauncherUpdateService launcherUpdateService,
        ISocialLinksService socialLinksService,
        ISettingsService settingsService,
        IConfigDatSettingsService configDatSettingsService,
        ILocalizationService localizationService,
        ISnackbarService snackbarService,
        IContentDialogService contentDialogService)
    {
        ViewModel = viewModel;
        DataContext = ViewModel;

        _authService = authService;
        _gameService = gameService;
        _heartbeatService = heartbeatService;
        _launcherUpdateService = launcherUpdateService;
        _socialLinksService = socialLinksService;
        _settingsService = settingsService;
        _configDatSettingsService = configDatSettingsService;
        _localizationService = localizationService;
        _snackbarService = snackbarService;
        _contentDialogService = contentDialogService;
        _availableLauncherLanguages = _localizationService.AvailableLanguages
            .Select(c => new LauncherLanguageInfo(c))
            .ToList();
        _localizationService.LanguageChanged += OnLanguageChanged;

        InitializeComponent();
        GeneralSettingsContent.DataContext = _generalSettingsOverlayViewModel;
        LauncherLanguageComboBox.ItemsSource = _availableLauncherLanguages;
        LauncherLanguageComboBox.DisplayMemberPath = nameof(LauncherLanguageInfo.DisplayName);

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
            Text = _localizationService["AppTitle"],
            Icon = Drawing.SystemIcons.Application,
            Visible = false
        };

        var trayMenu = new Forms.ContextMenuStrip();
        _trayOpenLauncherMenuItem = new Forms.ToolStripMenuItem();
        _trayOpenLauncherMenuItem.Click += (_, _) => RestoreFromTray();
        _trayExitMenuItem = new Forms.ToolStripMenuItem();
        _trayExitMenuItem.Click += (_, _) => TryExitFromTray();
        trayMenu.Items.Add(_trayOpenLauncherMenuItem);
        trayMenu.Items.Add(_trayExitMenuItem);
        _trayIcon.ContextMenuStrip = trayMenu;
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

        RefreshLocalizedStaticTexts();
    }

    public MainViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        AccountUsernameText.Text = ResolveAccountDisplayName();

        RootFrame.Content = App.Services.GetRequiredService<HomePage>();

        // Initialize main ViewModel
        await ViewModel.InitializeCommand.ExecuteAsync(null);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await PromptForLauncherUpdateAsync();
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
        {
            _localizationService.LanguageChanged -= OnLanguageChanged;
            return;
        }

        if (IsGameRunning())
        {
            e.Cancel = true;
            System.Windows.MessageBox.Show(
                _localizationService["Main.Warning.CloseGameBeforeClosing"],
                _localizationService["AppTitle"],
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return;
        }

        _localizationService.LanguageChanged -= OnLanguageChanged;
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
        var configDatPath = GetConfigDatPath(installPath);
        if (configDatPath != null &&
            File.Exists(configDatPath) &&
            !_configDatSettingsService.TryLoad(installPath, _settingsService.Settings, out var loadError))
        {
            System.Windows.MessageBox.Show(
                _localizationService.GetString("Main.Settings.LoadConfigDatError", loadError),
                _localizationService["Settings.Title"],
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
        }

        _generalSettingsOverlayViewModel.LoadFrom(_settingsService.Settings);
        LoadUserSettingsControls();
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
        ApplyUserSettingsControls();

        var installPath = _settingsService.Settings.InstallPath;
        var configDatPath = GetConfigDatPath(installPath);
        if (configDatPath != null &&
            File.Exists(configDatPath) &&
            !_configDatSettingsService.TrySave(installPath, _settingsService.Settings, out var saveError))
        {
            System.Windows.MessageBox.Show(
                _localizationService.GetString("Main.Settings.SaveConfigDatError", saveError),
                _localizationService["Settings.Title"],
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
        }

        await _settingsService.SaveAsync();
    }

    private async void SettingsDefaultButton_Click(object sender, RoutedEventArgs e)
    {
        _generalSettingsOverlayViewModel.ResetToDefaults();
        _generalSettingsOverlayViewModel.ApplyTo(_settingsService.Settings);
        ApplyUserSettingsControls();

        var installPath = _settingsService.Settings.InstallPath;
        var configDatPath = GetConfigDatPath(installPath);
        if (configDatPath != null &&
            File.Exists(configDatPath) &&
            !_configDatSettingsService.TrySave(installPath, _settingsService.Settings, out var saveError))
        {
            System.Windows.MessageBox.Show(
                _localizationService.GetString("Main.Settings.SaveDefaultConfigDatError", saveError),
                _localizationService["Settings.Title"],
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
        }

        await _settingsService.SaveAsync();
    }

    private void BrowseInstallPathButton_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = _localizationService["Main.Settings.SelectInstallDirectory"],
            UseDescriptionForTitle = true,
            SelectedPath = string.IsNullOrWhiteSpace(InstallPathTextBox.Text)
                ? @"C:\Arcane"
                : InstallPathTextBox.Text.Trim()
        };

        if (dialog.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            InstallPathTextBox.Text = dialog.SelectedPath;
        }
    }

    private void LogoutButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsGameRunning())
        {
            System.Windows.MessageBox.Show(
                _localizationService["Main.Warning.CloseGameBeforeLogout"],
                _localizationService["AppTitle"],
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

    private async Task PromptForLauncherUpdateAsync()
    {
        if (_hasPromptedForLauncherUpdate || !_launcherUpdateService.IsUpdateAvailable)
            return;

        _hasPromptedForLauncherUpdate = true;

        var latestVersion = _launcherUpdateService.LatestVersion ?? _localizationService["Unknown"];
        var shouldInstall = System.Windows.MessageBox.Show(
            _localizationService.GetString("Info.LauncherUpdatePrompt", latestVersion),
            _localizationService["Info.UpdateAvailable"],
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Information);

        if (shouldInstall != System.Windows.MessageBoxResult.Yes)
            return;

        try
        {
            IsEnabled = false;
            Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;

            await _launcherUpdateService.DownloadUpdateAsync();
            _launcherUpdateService.ApplyUpdateAndRestart();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                _localizationService.GetString("Error.LauncherUpdateFailed", ex.Message),
                _localizationService["Error.Title"],
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
        }
        finally
        {
            Mouse.OverrideCursor = null;
            IsEnabled = true;
        }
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

        return _localizationService["Main.AccountDefault"];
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
                _localizationService["Main.Warning.CloseGameBeforeExit"],
                _localizationService["AppTitle"],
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
        if (UserSettingsContent != null) UserSettingsContent.Visibility = Visibility.Collapsed;

        // Show selected section
        switch (selectedItem.Id)
        {
            case "General":
                if (GeneralSettingsContent != null) GeneralSettingsContent.Visibility = Visibility.Visible;
                if (SettingsTitleText != null) SettingsTitleText.Text = _localizationService["Settings.General"];
                break;
            case "User":
                if (UserSettingsContent != null) UserSettingsContent.Visibility = Visibility.Visible;
                if (SettingsTitleText != null) SettingsTitleText.Text = _localizationService["Settings.UserSettings"];
                break;
        }
    }

    private void LoadUserSettingsControls()
    {
        _isLoadingUserSettingsControls = true;
        try
        {
            var settings = _settingsService.Settings;
            InstallPathTextBox.Text = settings.InstallPath ?? string.Empty;

            var languageCode = string.IsNullOrWhiteSpace(settings.Language)
                ? _localizationService.CurrentCulture.TwoLetterISOLanguageName
                : settings.Language.Trim();

            var selectedLanguage = _availableLauncherLanguages
                .FirstOrDefault(l => l.Culture.TwoLetterISOLanguageName.Equals(
                    languageCode,
                    StringComparison.OrdinalIgnoreCase));

            LauncherLanguageComboBox.SelectedItem = selectedLanguage ?? _availableLauncherLanguages.FirstOrDefault();
        }
        finally
        {
            _isLoadingUserSettingsControls = false;
        }
    }

    private void ApplyUserSettingsControls()
    {
        var installPath = InstallPathTextBox.Text?.Trim() ?? string.Empty;
        _settingsService.SetInstallPath(installPath);

        if (LauncherLanguageComboBox.SelectedItem is not LauncherLanguageInfo selectedLanguage)
            return;

        var languageCode = selectedLanguage.Culture.TwoLetterISOLanguageName;
        _settingsService.Settings.Language = languageCode;
        _localizationService.SetLanguage(languageCode);
    }

    private void LauncherLanguageComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isLoadingUserSettingsControls)
            return;

        if (LauncherLanguageComboBox.SelectedItem is not LauncherLanguageInfo selectedLanguage)
            return;

        var languageCode = selectedLanguage.Culture.TwoLetterISOLanguageName;
        _settingsService.Settings.Language = languageCode;
        _localizationService.SetLanguage(languageCode);
    }

    private static string? GetConfigDatPath(string? installPath)
    {
        return string.IsNullOrWhiteSpace(installPath)
            ? null
            : Path.Combine(installPath, "Config.dat");
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        RefreshLocalizedStaticTexts();
    }

    private void RefreshLocalizedStaticTexts()
    {
        _trayIcon.Text = _localizationService["AppTitle"];
        _trayOpenLauncherMenuItem.Text = _localizationService["Main.Tray.OpenLauncher"];
        _trayExitMenuItem.Text = _localizationService["Main.Tray.Exit"];

        foreach (var page in SettingsPages)
        {
            page.Title = page.Id switch
            {
                "General" => _localizationService["Settings.General"],
                "User" => _localizationService["Settings.UserSettings"],
                _ => page.Title
            };
        }

        if (SettingsTitleText != null)
        {
            SettingsTitleText.Text = SettingsList?.SelectedItem is SettingsPageItem selected
                ? selected.Id switch
                {
                    "User" => _localizationService["Settings.UserSettings"],
                    _ => _localizationService["Settings.General"]
                }
                : _localizationService["Settings.General"];
        }

        if (string.IsNullOrWhiteSpace(_authService.CurrentUsername) &&
            string.IsNullOrWhiteSpace(_settingsService.Settings.LastUsername))
        {
            AccountUsernameText.Text = _localizationService["Main.AccountDefault"];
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
