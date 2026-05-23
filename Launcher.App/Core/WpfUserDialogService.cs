using System.Windows;
using Launcher.Presentation.Abstractions;
using Launcher.App.Views.Windows;

namespace Launcher.App.Core;

public sealed class WpfUserDialogService : IUserDialogService
{
    public void ShowInformation(string title, string message)
    {
        System.Windows.MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public void ShowWarning(string title, string message)
    {
        System.Windows.MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public string? PromptText(string title, string message, string initialValue)
    {
        var dialog = new TextInputDialogWindow(title, message, initialValue);
        var owner = System.Windows.Application.Current?.MainWindow;
        if (owner is { IsVisible: true } && !ReferenceEquals(owner, dialog))
            dialog.Owner = owner;

        dialog.ShowDialog();
        return dialog.Accepted ? dialog.InputValue : null;
    }
}
