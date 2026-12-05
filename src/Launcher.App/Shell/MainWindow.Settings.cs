using System.IO;
using System.Windows;
using System.Windows.Input;
using Launcher.Domain;
using Launcher.Domain.Game;
using Launcher.Presentation.ViewModels;
using Forms = System.Windows.Forms;

namespace Launcher.App;

public partial class MainWindow
{
    public List<SettingsPageItem> SettingsPages { get; } = new()
    {
        new() { Id = "General" },
        new() { Id = "User" },
        new() { Id = "Accounts" }
    };

    private async void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsSettingsLocked())
        {
            System.Windows.MessageBox.Show(
                _localizationService["Main.Settings.DownloadFirst"],
                _localizationService["Settings.Title"],
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return;
        }

        await _settingsState.LoadAsync();

        var installPath = _settingsState.Current.InstallPath;
        if (HasConfigDat(installPath) &&
            !_configDatSettingsService.TryLoad(installPath, _settingsState.Current, out var loadError))
        {
            System.Windows.MessageBox.Show(
                _localizationService.GetString("Main.Settings.LoadConfigDatError", loadError),
                _localizationService["Settings.Title"],
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
        }

        _generalSettingsOverlayViewModel.LoadFrom(_settingsState.Current);
        LoadUserSettingsControls();
        RefreshAccountsSettingsControls();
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
        if (IsSettingsLocked())
            return;

        SetSettingsOverlayVisible(false);
        _generalSettingsOverlayViewModel.ApplyTo(_settingsState.Current);
        ApplyUserSettingsControls();

        var installPath = _settingsState.Current.InstallPath;
        if (HasConfigDat(installPath) &&
            !_configDatSettingsService.TrySave(installPath, _settingsState.Current, out var saveError))
        {
            System.Windows.MessageBox.Show(
                _localizationService.GetString("Main.Settings.SaveConfigDatError", saveError),
                _localizationService["Settings.Title"],
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
        }

        await _settingsState.SaveAsync();
        await _gameService.CheckForUpdatesAsync();
    }

    private async void SettingsDefaultButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsSettingsLocked())
            return;

        _generalSettingsOverlayViewModel.ResetToDefaults();
        _generalSettingsOverlayViewModel.ApplyTo(_settingsState.Current);
        ApplyUserSettingsControls();

        var installPath = _settingsState.Current.InstallPath;
        if (HasConfigDat(installPath) &&
            !_configDatSettingsService.TrySave(installPath, _settingsState.Current, out var saveError))
        {
            System.Windows.MessageBox.Show(
                _localizationService.GetString("Main.Settings.SaveDefaultConfigDatError", saveError),
                _localizationService["Settings.Title"],
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
        }

        await _settingsState.SaveAsync();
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

    private bool IsSettingsLocked()
    {
        return _gameService.GameInfo.State is GameState.Downloading or GameState.Installing or GameState.Repairing;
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
        if (AccountsSettingsContent != null) AccountsSettingsContent.Visibility = Visibility.Collapsed;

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
            case "Accounts":
                if (AccountsSettingsContent != null) AccountsSettingsContent.Visibility = Visibility.Visible;
                if (SettingsTitleText != null) SettingsTitleText.Text = _localizationService["Settings.Accounts"];
                RefreshAccountsSettingsControls();
                break;
        }
    }

    private void LoadUserSettingsControls()
    {
        _isLoadingUserSettingsControls = true;
        try
        {
            var settings = _settingsState.Current;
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
        _settingsState.Current.InstallPath = string.IsNullOrWhiteSpace(installPath)
            ? ArcaneProduct.DefaultGameInstallPath
            : installPath;

        if (LauncherLanguageComboBox.SelectedItem is not LauncherLanguageInfo selectedLanguage)
            return;

        var languageCode = selectedLanguage.Culture.TwoLetterISOLanguageName;
        _settingsState.Current.Language = languageCode;
        _localizationService.SetLanguage(languageCode);
    }

    private void LauncherLanguageComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isLoadingUserSettingsControls)
            return;

        if (LauncherLanguageComboBox.SelectedItem is not LauncherLanguageInfo selectedLanguage)
            return;

        var languageCode = selectedLanguage.Culture.TwoLetterISOLanguageName;
        _settingsState.Current.Language = languageCode;
        _localizationService.SetLanguage(languageCode);
    }

    private static string? GetConfigDatPath(string? installPath)
    {
        return string.IsNullOrWhiteSpace(installPath)
            ? null
            : Path.Combine(installPath, "Config.dat");
    }

    private static bool HasConfigDat(string? installPath)
    {
        var configDatPath = GetConfigDatPath(installPath);
        return configDatPath != null && File.Exists(configDatPath);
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
