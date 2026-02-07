using System.Net.Http;
using System.Windows;
using Launcher.Core;
using Launcher.Models;
using Launcher.Services;
using Launcher.Services.Gameforge;
using Launcher.Services.Interfaces;
using Launcher.ViewModels;
using Launcher.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wpf.Ui;
using Wpf.Ui.Abstractions;

namespace Launcher;

public partial class App : System.Windows.Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();
        ConfigureServices(services);
        Services = services.BuildServiceProvider();

        var mainWindow = Services.GetRequiredService<MainWindow>();
        mainWindow.Show();
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        // Logging
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Debug);
            builder.AddDebug();
        });

        // HttpClient factory for proper lifecycle management
        services.AddHttpClient();

        // WPF-UI services
        services.AddSingleton<INavigationViewPageProvider, PageService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<ISnackbarService, SnackbarService>();
        services.AddSingleton<IContentDialogService, ContentDialogService>();

        // Configuration
        services.AddSingleton<GameforgeLauncherSettings>();

        // Core services
        services.AddSingleton<IHwidService, HwidService>();
        services.AddSingleton<IHeartbeatService, HeartbeatService>();
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<ICloudStorageService, BackblazeService>();
        services.AddSingleton<IDownloadService, DownloadService>();
        services.AddSingleton<IGameforgeLauncherEmulatorFactory, GameforgeLauncherEmulatorFactory>();
        services.AddSingleton<IGameService, GameService>();
        services.AddSingleton<ILauncherUpdateService, LauncherUpdateService>();
        services.AddSingleton<IAuthService, AuthService>();

        // ViewModels
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddTransient<DownloadViewModel>();

        // Views
        services.AddSingleton<MainWindow>();
        services.AddSingleton<HomePage>();
        services.AddSingleton<SettingsPage>();
    }
}
