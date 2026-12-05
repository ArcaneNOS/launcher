using System.Windows;
using System.Windows.Input;

namespace Launcher.App.Views.Windows;

public partial class TextInputDialogWindow : Window
{
    public TextInputDialogWindow(string title, string message, string initialValue)
    {
        InitializeComponent();
        DialogTitleText.Text = title;
        DialogMessageText.Text = message;
        InputTextBox.Text = initialValue;
        Loaded += (_, _) =>
        {
            InputTextBox.Focus();
            InputTextBox.CaretIndex = InputTextBox.Text.Length;
        };
    }

    public string InputValue => InputTextBox.Text.Trim();
    public bool Accepted { get; private set; }

    private void CreateButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(InputTextBox.Text))
        {
            ErrorText.Text = "Username is required.";
            ErrorText.Visibility = Visibility.Visible;
            InputTextBox.Focus();
            return;
        }

        Accepted = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        Accepted = false;
        Close();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject))
            return;

        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is System.Windows.Controls.Button)
                return true;

            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }

        return false;
    }
}
