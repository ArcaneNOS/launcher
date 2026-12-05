using System.Net.Http;
using Launcher.App.Core;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Application.Game;
using Launcher.Application.Settings;
using Launcher.Application.Updates;
using Launcher.App.Views.Pages;
using Launcher.App.Views.Windows;
using Launcher.Infrastructure.Auth;
using Launcher.Infrastructure.Downloads;
using Launcher.Infrastructure.Game;
using Launcher.Infrastructure.Gameforge;
using Launcher.Infrastructure.Localization;
using Launcher.Infrastructure.News;
using Launcher.Infrastructure.Settings;
using Launcher.Infrastructure.Social;
using Launcher.Infrastructure.Storage;
using Launcher.Infrastructure.SystemInfo;
using Launcher.Infrastructure.Updates;
using Launcher.Presentation.Abstractions;
using Launcher.Presentation.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wpf.Ui;
using Wpf.Ui.Abstractions;

namespace Launcher.App;

internal static class LauncherServices
{
    public static ServiceProvider Build(LauncherEndpoints endpoints, IAppDataPathProvider paths)
    {
        var services = new ServiceCollection();
        services.AddSingleton(endpoints);
        services.AddSingleton(paths);
        AddInfrastructure(services);
        AddUseCases(services);
        AddPresentation(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private static void AddInfrastructure(IServiceCollection services)
    {
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Debug);
            builder.AddDebug();
        });

        services.AddSingleton<ILoggerProvider>(provider => new FileLoggerProvider(
            System.IO.Path.Combine(provider.GetRequiredService<IAppDataPathProvider>().ArcaneLauncherFolder, "logs")));
        services.AddHttpClient();
        services.AddHttpClient(nameof(LauncherEndpoints))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });

        services.AddSingleton<ISettingsRepository, SettingsRepository>();
        services.AddSingleton<IProtectedDataProtector, WindowsProtectedDataProtector>();
        services.AddSingleton<ICredentialStore, CredentialStore>();
        services.AddSingleton<IAuthTokenValidator, JwtAuthTokenValidator>();
        services.AddSingleton<HwidService>();
        services.AddSingleton<IAuthGateway, AuthGateway>();
        services.AddSingleton<IHeartbeatClient, HeartbeatClient>();
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<INewsService, NewsService>();
        services.AddSingleton<IConfigDatSettingsService, ConfigDatSettingsService>();
        services.AddSingleton<ISocialLinksService, SocialLinksService>();
        services.AddHttpClient<ICloudStorageService, CdnCloudStorage>(client =>
            {
                client.BaseAddress = CdnCloudStorage.ResolveBaseUri();
                // Game payloads routinely take longer than HttpClient's default 100-second
                // overall timeout; CdnCloudStorage applies its own headers/stall timeouts.
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                // CdnCloudStorage requests HTTP/2, so parallel full-file and delta-range transfers
                // multiplex over a couple of connections. The caps below only bite on the HTTP/1.1
                // fallback (e.g. an antivirus TLS proxy without h2): without them, 32 workers
                // churning through stall/watchdog retries have exhausted players' NAT tables
                // and ephemeral ports badly enough that only a reboot recovered.
                EnableMultipleHttp2Connections = true,
                MaxConnectionsPerServer = 32,
                ConnectTimeout = TimeSpan.FromSeconds(15),
            });
        services.AddSingleton<IDownloadService, DownloadService>();
        services.AddSingleton<GameforgeLauncherSettings>();
        services.AddSingleton<GameforgeSessionRegistry>();
        services.AddSingleton<GameforgeJsonRpcHandler>();
        services.AddSingleton<GameforgePipeServerHost>();
        services.AddSingleton<IGameforgeLauncherEmulatorFactory, GameforgeLauncherEmulatorFactory>();
        services.AddSingleton<IGameClientLifetimeMonitor, GameClientLifetimePipeMonitor>();
        services.AddSingleton<IGameService, GameService>();
        services.AddSingleton<ILauncherUpdateService, LauncherUpdateService>();
    }

    private static void AddUseCases(IServiceCollection services)
    {
        services.AddSingleton<ISignInUseCase, SignInUseCase>();
        services.AddSingleton<IAutoSignInUseCase, AutoSignInUseCase>();
        services.AddSingleton<ILoadSavedCredentialsUseCase, LoadSavedCredentialsUseCase>();
        services.AddSingleton<ISignOutUseCase, SignOutUseCase>();
        services.AddSingleton<ICreateLinkedAccountUseCase, CreateLinkedAccountUseCase>();
        services.AddSingleton<IInitializeHomeUseCase, InitializeHomeUseCase>();
        services.AddSingleton<IPlayGameUseCase, PlayGameUseCase>();
        services.AddSingleton<ISaveSettingsUseCase, SaveSettingsUseCase>();
        services.AddSingleton<ICheckLauncherUpdateUseCase, CheckLauncherUpdateUseCase>();
    }

    private static void AddPresentation(IServiceCollection services)
    {
        services.AddSingleton<INavigationViewPageProvider, PageService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<ISnackbarService, SnackbarService>();
        services.AddSingleton<IContentDialogService, ContentDialogService>();

        services.AddSingleton<IExternalLinkService, WpfExternalLinkService>();
        services.AddSingleton<IUserDialogService, WpfUserDialogService>();
        services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
        services.AddSingleton<AuthenticationSession>();
        services.AddSingleton<LauncherSettingsState>();

        services.AddSingleton<LocalizationSource>();
        services.AddSingleton<LoginDialog>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddTransient<LoginViewModel>();
        services.AddTransient<DownloadViewModel>();
        services.AddSingleton<GeneralSettingsOverlayViewModel>();

        services.AddSingleton<MainWindow>();
        services.AddSingleton<HomePage>();
        services.AddSingleton<SettingsPage>();
        services.AddTransient<LoginWindow>();
    }
}
