using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Launcher.App.Core;
using Launcher.Application.Abstractions;
using Launcher.Presentation.ViewModels;
using Forms = System.Windows.Forms;

namespace Launcher.App.Views.Windows;

public partial class LoginWindow : Window
{
    private const double BasePanelWidth = 557d;
    private const double BasePanelHeight = 620d;
    private const double WindowWidthReductionPx = 20d;
    private const double WindowHeightReductionPx = 120d;
    private const double MinWindowWidthPx = 360d;
    private const double MinWindowHeightPx = 320d;
    private readonly AuthenticationSession _authenticationSession;
    private readonly ISocialLinksService _socialLinksService;
    public bool SuppressAutoLogin { get; set; }
    public bool ForceRememberAccount { get; set; }

    public LoginWindow(
        LoginViewModel viewModel,
        ISocialLinksService socialLinksService,
        AuthenticationSession authenticationSession)
    {
        ViewModel = viewModel;
        _socialLinksService = socialLinksService;
        _authenticationSession = authenticationSession;
        DataContext = ViewModel;

        InitializeComponent();

        Loaded += OnLoaded;
        Closed += OnClosed;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public LoginViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        FitToCursorMonitor();
        ViewModel.ForceRememberAccount = ForceRememberAccount;
        await ViewModel.InitializeAsync(SuppressAutoLogin);

        if (!string.IsNullOrEmpty(ViewModel.Password))
            PasswordBox.Password = ViewModel.Password;

        UpdatePasswordPlaceholderVisibility();

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();

        if (!SuppressAutoLogin &&
            ViewModel.AutoLogin &&
            !string.IsNullOrWhiteSpace(ViewModel.Username) &&
            !string.IsNullOrWhiteSpace(ViewModel.Password))
            await ViewModel.LoginCommand.ExecuteAsync(null);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LoginViewModel.IsLoggedIn) || !ViewModel.IsLoggedIn)
            return;

        _authenticationSession.Set(
            ViewModel.CurrentToken,
            ViewModel.LoggedInUsername,
            ViewModel.CurrentAccountId,
            ViewModel.CurrentAccountNumericId);
        DialogResult = true;
    }

    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox passwordBox)
            ViewModel.Password = passwordBox.Password;

        UpdatePasswordPlaceholderVisibility();
    }

    private void PasswordBox_FocusChanged(object sender, RoutedEventArgs e)
    {
        UpdatePasswordPlaceholderVisibility();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void FacebookButton_Click(object sender, RoutedEventArgs e)
    {
        ExternalLinkHelper.Open(_socialLinksService.FacebookUrl);
    }

    private void TwitchButton_Click(object sender, RoutedEventArgs e)
    {
        ExternalLinkHelper.Open(_socialLinksService.TwitchUrl);
    }

    private void DiscordButton_Click(object sender, RoutedEventArgs e)
    {
        ExternalLinkHelper.Open(_socialLinksService.DiscordUrl);
    }

    private void FitToCursorMonitor()
    {
        var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
        var dpi = VisualTreeHelper.GetDpi(this);

        var leftDip = screen.WorkingArea.Left / dpi.DpiScaleX;
        var topDip = screen.WorkingArea.Top / dpi.DpiScaleY;
        var widthDip = screen.WorkingArea.Width / dpi.DpiScaleX;
        var heightDip = screen.WorkingArea.Height / dpi.DpiScaleY;

        var maxScale = Math.Min((widthDip * 0.45) / BasePanelWidth, (heightDip * 0.62) / BasePanelHeight);
        var scale = Math.Clamp(maxScale, 0.75, 1.12);
        var targetWidth = Math.Max(MinWindowWidthPx, (BasePanelWidth * scale) - WindowWidthReductionPx);
        var targetHeight = Math.Max(MinWindowHeightPx, (BasePanelHeight * scale) - WindowHeightReductionPx);

        Width = targetWidth;
        Height = targetHeight;
        Left = leftDip + (widthDip - targetWidth) / 2;
        Top = topDip + (heightDip - targetHeight) / 2;
    }

    private void Root_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed)
            DragMove();
    }

    private void UpdatePasswordPlaceholderVisibility()
    {
        if (PasswordPlaceholder == null || PasswordBox == null)
            return;

        PasswordPlaceholder.Visibility =
            string.IsNullOrEmpty(PasswordBox.Password) && !PasswordBox.IsKeyboardFocusWithin
                ? Visibility.Visible
                : Visibility.Collapsed;
    }
}
