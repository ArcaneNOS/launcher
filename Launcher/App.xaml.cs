using System.Net.Http;
using System.Windows;
using Launcher.Core;
using Launcher.Models;
using Launcher.Services;
using Launcher.Services.Gameforge;
using Launcher.Services.Interfaces;
using Launcher.ViewModels;
using Launcher.Views.Pages;
using Launcher.Views.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wpf.Ui;
using Wpf.Ui.Abstractions;

namespace Launcher;

public partial class App : System.Windows.Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();
        ConfigureServices(services);
        Services = services.BuildServiceProvider();

        var settingsService = Services.GetRequiredService<ISettingsService>();
        await settingsService.LoadAsync();

        var localizationService = Services.GetRequiredService<ILocalizationService>();
        var savedLanguage = settingsService.Settings.Language;
        if (!string.IsNullOrEmpty(savedLanguage))
            localizationService.SetLanguage(savedLanguage);

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var loginWindow = Services.GetRequiredService<LoginWindow>();
        var isAuthenticated = loginWindow.ShowDialog() == true;

        if (!isAuthenticated)
        {
            Shutdown();
            return;
        }

        var mainWindow = Services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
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
        services.AddSingleton<INewsService, NewsService>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IConfigDatSettingsService, ConfigDatSettingsService>();
        services.AddSingleton<ISocialLinksService, SocialLinksService>();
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
        services.AddTransient<LoginViewModel>();
        services.AddTransient<DownloadViewModel>();

        // Views
        services.AddSingleton<MainWindow>();
        services.AddSingleton<HomePage>();
        services.AddSingleton<SettingsPage>();
        services.AddTransient<LoginWindow>();
    }
}
