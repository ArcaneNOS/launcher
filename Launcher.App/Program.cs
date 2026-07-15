using Launcher.Domain;
using Launcher.Application.Settings;
using Launcher.Infrastructure.Settings;
using Velopack;

namespace Launcher.App;

public static class Program
{
    private static Mutex? _singleInstanceMutex;

    [STAThread]
    public static void Main(string[] args)
    {
        if (ConfigureInstallPathUseCase.TryReadInstallPathArgument(args, out var installPath))
        {
            try
            {
                var useCase = new ConfigureInstallPathUseCase(
                    new SettingsRepository(new AppDataPathProvider()));
                useCase.ExecuteAsync(installPath).GetAwaiter().GetResult();
            }
            catch
            {
                Environment.ExitCode = 1;
            }

            return;
        }

        // Keep the Velopack lifecycle hooks so launchers installed by the legacy
        // 1.1.x updater can apply this release. Launcher updates after 1.2 use the
        // external Arcane updater instead.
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
