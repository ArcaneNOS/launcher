using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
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

public partial class App : System.Windows.Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();
        ConfigureServices(services);
        Services = services.BuildServiceProvider();
        var startupLogger = Services.GetRequiredService<ILogger<App>>();
        RegisterUnhandledExceptionLogging(startupLogger);
        LogLauncherIdentity(startupLogger);

        var settingsState = Services.GetRequiredService<LauncherSettingsState>();
        await settingsState.LoadAsync();

        var localizationService = Services.GetRequiredService<ILocalizationService>();
        var savedLanguage = settingsState.Current.Language;
        if (!string.IsNullOrEmpty(savedLanguage))
            localizationService.SetLanguage(savedLanguage);

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var authenticationSession = Services.GetRequiredService<AuthenticationSession>();
        var attemptedStartupAutoLogin = false;
        var isAuthenticated = false;
        var credentialStore = Services.GetRequiredService<ICredentialStore>();
        var hasSavedCredentials = credentialStore.HasSavedCredentials;

        if (settingsState.Current.AutoLoginEnabled || hasSavedCredentials)
        {
            attemptedStartupAutoLogin = true;
            var autoSignInUseCase = Services.GetRequiredService<IAutoSignInUseCase>();
            var autoSignInResult = await autoSignInUseCase.ExecuteAsync();
            if (autoSignInResult.Success)
            {
                var username = autoSignInResult.Value.AccountName ?? settingsState.Current.LastUsername ?? string.Empty;
                authenticationSession.Set(
                    autoSignInResult.Value.Token,
                    username,
                    autoSignInResult.Value.AccountSlotId,
                    autoSignInResult.Value.AccountId);
                await settingsState.LoadAsync();
                isAuthenticated = true;
            }
        }

        if (!isAuthenticated)
        {
            var loginWindow = Services.GetRequiredService<LoginWindow>();
            loginWindow.SuppressAutoLogin = attemptedStartupAutoLogin;
            isAuthenticated = loginWindow.ShowDialog() == true;
        }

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
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Debug);
            builder.AddDebug();
            builder.AddProvider(new FileLoggerProvider(
                System.IO.Path.Combine(new AppDataPathProvider().ArcaneLauncherFolder, "logs")));
        });

        services.AddHttpClient();

        services.AddSingleton<INavigationViewPageProvider, PageService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<ISnackbarService, SnackbarService>();
        services.AddSingleton<IContentDialogService, ContentDialogService>();

        services.AddSingleton<IExternalLinkService, WpfExternalLinkService>();
        services.AddSingleton<IUserDialogService, WpfUserDialogService>();
        services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
        services.AddSingleton<AuthenticationSession>();
        services.AddSingleton<LauncherSettingsState>();

        services.AddSingleton<IAppDataPathProvider, AppDataPathProvider>();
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

        services.AddSingleton<ISignInUseCase, SignInUseCase>();
        services.AddSingleton<IAutoSignInUseCase, AutoSignInUseCase>();
        services.AddSingleton<ILoadSavedCredentialsUseCase, LoadSavedCredentialsUseCase>();
        services.AddSingleton<ISignOutUseCase, SignOutUseCase>();
        services.AddSingleton<ICreateLinkedAccountUseCase, CreateLinkedAccountUseCase>();
        services.AddSingleton<IInitializeHomeUseCase, InitializeHomeUseCase>();
        services.AddSingleton<IPlayGameUseCase, PlayGameUseCase>();
        services.AddSingleton<ISaveSettingsUseCase, SaveSettingsUseCase>();
        services.AddSingleton<ICheckLauncherUpdateUseCase, CheckLauncherUpdateUseCase>();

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

    private static void LogLauncherIdentity(ILogger logger)
    {
        var processPath = Environment.ProcessPath ?? typeof(App).Assembly.Location;
        var infrastructurePath = typeof(CdnCloudStorage).Assembly.Location;

        LogFileIdentity(logger, "Launcher binary identity", processPath);
        LogFileIdentity(logger, "Launcher infrastructure identity", infrastructurePath);
    }

    private static void RegisterUnhandledExceptionLogging(ILogger logger)
    {
        Current.DispatcherUnhandledException += (_, args) =>
        {
            logger.LogCritical(args.Exception, "Unhandled dispatcher exception");
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                logger.LogCritical(
                    exception,
                    "Unhandled application domain exception; terminating: {IsTerminating}",
                    args.IsTerminating);
            }
            else
            {
                logger.LogCritical(
                    "Unhandled application domain exception object: {ExceptionObject}; terminating: {IsTerminating}",
                    args.ExceptionObject,
                    args.IsTerminating);
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            logger.LogError(args.Exception, "Unobserved task exception");
        };
    }

    private static void LogFileIdentity(ILogger logger, string label, string? path)
    {
        FileVersionInfo? versionInfo = null;
        DateTime? lastWriteUtc = null;

        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            versionInfo = FileVersionInfo.GetVersionInfo(path);
            lastWriteUtc = File.GetLastWriteTimeUtc(path);
        }

        logger.LogInformation(
            "{Label}: path {Path}; product version {ProductVersion}; file version {FileVersion}; last write UTC {LastWriteUtc:O}",
            label,
            path ?? "unknown",
            versionInfo?.ProductVersion ?? "unknown",
            versionInfo?.FileVersion ?? "unknown",
            lastWriteUtc);
    }
}
