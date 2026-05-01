using System.Windows;
using Launcher.Presentation.Abstractions;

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
}