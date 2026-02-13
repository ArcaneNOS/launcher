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
        System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);

        // Single instance check - prevent multiple launchers
        _singleInstanceMutex = new Mutex(true, "Global\\ArcaneLauncher", out var isNewInstance);

        if (!isNewInstance)
        {
            System.Windows.MessageBox.Show(
                "Arcane launcher is already running.",
                "Arcane launcher",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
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
