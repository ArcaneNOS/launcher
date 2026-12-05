using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Launcher.App.Core;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Domain.Game;
using Launcher.Presentation.ViewModels;
using Launcher.App.Views.Pages;
using Wpf.Ui;
using Wpf.Ui.Controls;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace Launcher.App;

public partial class MainWindow : Window
{
    private readonly IContentDialogService _contentDialogService;
    private readonly IAutoSignInUseCase _autoSignInUseCase;
    private readonly AuthenticationSession _authenticationSession;
    private readonly ICredentialStore _credentialStore;
    private readonly ISignOutUseCase _signOutUseCase;
    private readonly IGameService _gameService;
    private readonly IHeartbeatClient _heartbeatClient;
    private readonly ILauncherUpdateService _launcherUpdateService;
    private readonly ISocialLinksService _socialLinksService;
    private readonly LauncherSettingsState _settingsState;
    private readonly IConfigDatSettingsService _configDatSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly IReadOnlyList<LauncherLanguageInfo> _availableLauncherLanguages;
    private readonly GeneralSettingsOverlayViewModel _generalSettingsOverlayViewModel;
    private readonly Forms.NotifyIcon _trayIcon;
    private readonly Forms.ToolStripMenuItem _trayOpenLauncherMenuItem;
    private readonly Forms.ToolStripMenuItem _trayExitMenuItem;
    private readonly BlurEffect _settingsBlurEffect = new() { Radius = 10 };
    private bool _hasPromptedForLauncherUpdate;
    private bool _isShuttingDown;
    private bool _isLoadingUserSettingsControls;

    private readonly ISnackbarService _snackbarService;
    private readonly HomePage _homePage;
    private readonly LoginDialog _loginDialog;

    public MainWindow(
        MainViewModel viewModel,
        HomePage homePage,
        LoginDialog loginDialog,
        IAutoSignInUseCase autoSignInUseCase,
        ISignOutUseCase signOutUseCase,
        IGameService gameService,
        IHeartbeatClient heartbeatClient,
        ILauncherUpdateService launcherUpdateService,
        ISocialLinksService socialLinksService,
        LauncherSettingsState settingsState,
        ICredentialStore credentialStore,
        IConfigDatSettingsService configDatSettingsService,
        ILocalizationService localizationService,
        ISnackbarService snackbarService,
        IContentDialogService contentDialogService,
        AuthenticationSession authenticationSession,
        GeneralSettingsOverlayViewModel generalSettingsOverlayViewModel)
    {
        _homePage = homePage;
        _loginDialog = loginDialog;
        ViewModel = viewModel;
        DataContext = ViewModel;

        _autoSignInUseCase = autoSignInUseCase;
        _signOutUseCase = signOutUseCase;
        _gameService = gameService;
        _heartbeatClient = heartbeatClient;
        _launcherUpdateService = launcherUpdateService;
        _socialLinksService = socialLinksService;
        _settingsState = settingsState;
        _credentialStore = credentialStore;
        _configDatSettingsService = configDatSettingsService;
        _localizationService = localizationService;
        _snackbarService = snackbarService;
        _contentDialogService = contentDialogService;
        _authenticationSession = authenticationSession;
        _generalSettingsOverlayViewModel = generalSettingsOverlayViewModel;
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
            Icon = LoadAppIcon(),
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
        await RefreshAccountDropdown();

        ApplySessionToHomePage(_homePage);
        RootFrame.Content = _homePage;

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

        if (_settingsState.Current.MinimizeToTray || IsGameRunning())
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
            HideToTray();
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

    private static Drawing.Icon LoadAppIcon()
    {
        try
        {
            using var stream = System.Windows.Application.GetResourceStream(new Uri("app.ico", UriKind.Relative))?.Stream;
            return stream is null
                ? Drawing.SystemIcons.Application
                : new Drawing.Icon(stream);
        }
        catch
        {
            return Drawing.SystemIcons.Application;
        }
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
                "Accounts" => _localizationService["Settings.Accounts"],
                _ => page.Title
            };
        }

        if (SettingsTitleText != null)
        {
            SettingsTitleText.Text = SettingsList?.SelectedItem is SettingsPageItem selected
                ? selected.Id switch
                {
                    "User" => _localizationService["Settings.UserSettings"],
                    "Accounts" => _localizationService["Settings.Accounts"],
                    _ => _localizationService["Settings.General"]
                }
                : _localizationService["Settings.General"];
        }

        if (string.IsNullOrWhiteSpace(_authenticationSession.Username) &&
            string.IsNullOrWhiteSpace(_settingsState.Current.LastUsername))
        {
            AccountUsernameText.Text = _localizationService["Main.AccountDefault"];
        }
    }
}
