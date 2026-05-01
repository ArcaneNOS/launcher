using Launcher.Domain;
using Velopack;

namespace Launcher.App;

public static class Program
{
    private static Mutex? _singleInstanceMutex;

    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().Run();
        System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);

        _singleInstanceMutex = new Mutex(true, $"Global\\{ArcaneProduct.SingleInstanceMutexName}", out var isNewInstance);

        if (!isNewInstance)
        {
            System.Windows.MessageBox.Show(
                "Arcane launcher is already running.",
                ArcaneProduct.LauncherTitle,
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