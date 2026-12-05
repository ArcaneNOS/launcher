using System.Windows;
using Launcher.App.Views.Pages;
using Launcher.Application.Auth;
using Launcher.Domain.Accounts;

namespace Launcher.App;

public partial class MainWindow
{
    private async void AccountButton_Click(object sender, RoutedEventArgs e)
    {
        AccountArrowRotate.Angle = AccountButton.IsChecked == true ? 180 : 0;
        if (AccountButton.IsChecked == true)
            await RefreshAccountDropdown();
    }

    private async void AddAccountButton_Click(object sender, RoutedEventArgs e)
    {
        await ShowAddAccountWindowAsync(IsGameRunning());
    }

    private async Task ShowAddAccountWindowAsync(bool preserveCurrentSession)
    {
        AccountButton.IsChecked = false;
        AccountArrowRotate.Angle = 0;
        var previous = _authenticationSession.Current;

        if (!_loginDialog.Show(suppressAutoLogin: true, owner: this, rememberAccount: true))
            return;

        await _settingsState.LoadAsync();
        if (preserveCurrentSession && previous.IsAuthenticated)
        {
            _authenticationSession.Set(
                previous.Token,
                previous.Username,
                previous.AccountId,
                previous.AccountNumericId);
            _settingsState.Current.SelectedAccountId = previous.AccountId;
            _settingsState.Current.LastUsername = previous.Username;
            await _settingsState.SaveAsync();
            await _settingsState.LoadAsync();
        }

        AccountUsernameText.Text = ResolveAccountDisplayName();
        if (RootFrame.Content is HomePage homePage)
        {
            ApplySessionToHomePage(homePage);
        }

        await RefreshAccountDropdown();
        RefreshAccountsSettingsControls();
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

        _heartbeatClient.Stop();
        _signOutUseCase.Execute();
        _authenticationSession.Clear();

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

        var isAuthenticated = _loginDialog.Show(suppressAutoLogin: true);

        if (!isAuthenticated)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _isShuttingDown = true;
            Close();
            return;
        }

        AccountUsernameText.Text = ResolveAccountDisplayName();
        _ = RefreshAccountDropdown();
        Show();
        Activate();
        ShowInTaskbar = true;

        if (!string.IsNullOrWhiteSpace(_authenticationSession.Token))
        {
            _heartbeatClient.Start(_authenticationSession.Token);
        }

        if (RootFrame.Content is HomePage reloggedHomePage)
        {
            ApplySessionToHomePage(reloggedHomePage);
        }
    }

    private string ResolveAccountDisplayName()
    {
        if (!string.IsNullOrWhiteSpace(_authenticationSession.Username))
            return _authenticationSession.Username.Trim();

        if (!string.IsNullOrWhiteSpace(_settingsState.Current.LastUsername))
            return _settingsState.Current.LastUsername.Trim();

        return _localizationService["Main.AccountDefault"];
    }

    private void ApplyAuthenticatedResult(AuthResult result)
    {
        var username = result.AccountName ?? _settingsState.Current.LastUsername ?? string.Empty;
        _authenticationSession.Set(result.Token, username, result.AccountSlotId, result.AccountId);
        if (!string.IsNullOrWhiteSpace(result.Token))
            _heartbeatClient.Start(result.Token);
    }

    private async Task RefreshAccountDropdown()
    {
        await _settingsState.LoadAsync();
    }

    private void RefreshAccountsSettingsControls()
    {
        if (AccountSettingsItemsPanel is null)
            return;

        AccountSettingsItemsPanel.Children.Clear();
        var currentOwnerAccountId = _authenticationSession.AccountNumericId;
        var accounts = _settingsState.Current.SavedAccounts
            .Where(account =>
                !string.IsNullOrWhiteSpace(account.Id) &&
                currentOwnerAccountId.HasValue &&
                account.IsLinkedAccount &&
                account.LinkedOwnerAccountId == currentOwnerAccountId.Value)
            .GroupBy(account => account.Id, StringComparer.Ordinal)
            .Select(group => group.OrderByDescending(account => account.LastUsedAt).First())
            .OrderByDescending(account => account.LastUsedAt)
            .Take(1)
            .ToArray();

        if (accounts.Length == 0)
        {
            AccountSettingsItemsPanel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = _localizationService["Settings.Accounts.Empty"],
                Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(220, 232, 255)),
                FontFamily = new System.Windows.Media.FontFamily("Open Sans"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold
            });
            return;
        }

        foreach (var account in accounts)
        {
            AccountSettingsItemsPanel.Children.Add(CreateAccountSettingsRow(account));
        }
    }

    private System.Windows.Controls.Grid CreateAccountSettingsRow(LauncherAccountProfile account)
    {
        var row = new System.Windows.Controls.Grid
        {
            Margin = new Thickness(0, 0, 0, 8)
        };
        row.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });

        var name = string.IsNullOrWhiteSpace(account.DisplayName) ? account.Username : account.DisplayName;
        var label = new System.Windows.Controls.TextBlock
        {
            Text = name,
            Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(23, 41, 78)),
            FontFamily = new System.Windows.Media.FontFamily("Open Sans"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        System.Windows.Controls.Grid.SetColumn(label, 0);
        row.Children.Add(label);

        var removeButton = new System.Windows.Controls.Button
        {
            Tag = account.Id,
            Width = 86,
            Height = 28,
            Content = _localizationService["Settings.Accounts.Delete"],
            Style = (Style)AccountSettingsItemsPanel.FindResource("SettingsBrowseButtonStyle"),
            IsEnabled = true
        };
        removeButton.Click += RemoveAccountButton_Click;
        System.Windows.Controls.Grid.SetColumn(removeButton, 1);
        row.Children.Add(removeButton);

        return row;
    }

    private async void RemoveAccountButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsSettingsLocked())
            return;

        if (sender is not System.Windows.Controls.Button { Tag: string accountId })
            return;

        var currentOwnerAccountId = _authenticationSession.AccountNumericId;
        await _settingsState.LoadAsync();
        var targetAccount = _settingsState.Current.SavedAccounts.FirstOrDefault(account => account.Id == accountId);
        if (targetAccount is null ||
            !targetAccount.IsLinkedAccount ||
            !currentOwnerAccountId.HasValue ||
            targetAccount.LinkedOwnerAccountId != currentOwnerAccountId.Value ||
            string.Equals(accountId, _authenticationSession.AccountId, StringComparison.Ordinal))
        {
            return;
        }

        await _credentialStore.RemoveAsync(accountId, CancellationToken.None);
        _settingsState.Current.SavedAccounts.RemoveAll(account =>
            account.Id == accountId &&
            account.IsLinkedAccount &&
            account.LinkedOwnerAccountId == currentOwnerAccountId.Value);
        if (string.Equals(_settingsState.Current.SelectedAccountId, accountId, StringComparison.Ordinal))
        {
            _settingsState.Current.SelectedAccountId = _authenticationSession.AccountId ??
                                                       _settingsState.Current.SavedAccounts.FirstOrDefault()?.Id;
            _settingsState.Current.LastUsername = _authenticationSession.Username ??
                                                  _settingsState.Current.SavedAccounts.FirstOrDefault()?.DisplayName;
        }

        await _settingsState.SaveAsync();
        await _settingsState.LoadAsync();
        RefreshAccountsSettingsControls();
        await RefreshAccountDropdown();
    }

    private void ApplySessionToHomePage(HomePage homePage)
    {
        if (!_authenticationSession.IsAuthenticated)
            return;

        homePage.ViewModel.ApplyAuthenticatedSession(
            _authenticationSession.Token,
            _authenticationSession.Username ?? string.Empty,
            _authenticationSession.AccountId,
            _authenticationSession.AccountNumericId);
    }
}
