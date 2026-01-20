using System.Windows;
using Velopack;

namespace Launcher;

public static class Program
{
    private static Mutex? _singleInstanceMutex;

    [STAThread]
    public static void Main(string[] args)
    {
        // Velopack doit etre initialise en premier, avant tout code WPF
        VelopackApp.Build().Run();

        // Single instance check - prevent multiple launchers
        _singleInstanceMutex = new Mutex(true, "Global\\MythicTaleLauncher", out var isNewInstance);

        if (!isNewInstance)
        {
            MessageBox.Show(
                "MythicTale Launcher is already running.",
                "MythicTale",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        try
        {
            var app = new App();
            app.InitializeComponent();
            app.Run();
        }
        finally
        {
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
        }
    }
}