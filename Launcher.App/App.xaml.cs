using System.Diagnostics;
using System.IO;
using System.Windows;
using Launcher.App.Core;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Domain;
using Launcher.Infrastructure.Settings;
using Launcher.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Launcher.App;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _services;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        ILogger<App>? logger = null;
        try
        {
            var endpoints = LauncherEndpoints.Load(AppContext.BaseDirectory,
                Environment.GetEnvironmentVariable(LauncherEndpoints.EnvironmentVariable));
            _services = LauncherServices.Build(endpoints, new AppDataPathProvider());
            logger = _services.GetRequiredService<ILogger<App>>();
            RegisterUnhandledExceptionLogging(logger);
            LogLauncherIdentity(logger);
            Resources[typeof(LocalizationSource)] = _services.GetRequiredService<LocalizationSource>();
            await ShowStartupWindowAsync(_services);
        }
        catch (Exception ex)
        {
            logger?.LogCritical(ex, "Launcher startup failed");
            var message = ex is InvalidDataException ? ex.Message : "The launcher could not start. Check the launcher log.";
            System.Windows.MessageBox.Show(message, ArcaneProduct.LauncherTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _services?.Dispose();
        }
        finally
        {
            base.OnExit(e);
        }
    }

    private async Task ShowStartupWindowAsync(IServiceProvider services)
    {
        var settingsState = services.GetRequiredService<LauncherSettingsState>();
        await settingsState.LoadAsync();

        var localizationService = services.GetRequiredService<ILocalizationService>();
        var savedLanguage = settingsState.Current.Language;
        if (!string.IsNullOrEmpty(savedLanguage))
            localizationService.SetLanguage(savedLanguage);

        var authenticationSession = services.GetRequiredService<AuthenticationSession>();
        var attemptedStartupAutoLogin = false;
        var isAuthenticated = false;
        var credentialStore = services.GetRequiredService<ICredentialStore>();
        var hasSavedCredentials = credentialStore.HasSavedCredentials;

        if (settingsState.Current.AutoLoginEnabled || hasSavedCredentials)
        {
            attemptedStartupAutoLogin = true;
            var autoSignInUseCase = services.GetRequiredService<IAutoSignInUseCase>();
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
            isAuthenticated = services.GetRequiredService<LoginDialog>().Show(attemptedStartupAutoLogin);
        }

        if (!isAuthenticated)
        {
            Shutdown();
            return;
        }

        var mainWindow = services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        mainWindow.Show();
    }

    private static void LogLauncherIdentity(ILogger logger)
    {
        LogFileIdentity(logger, "Launcher binary identity", Environment.ProcessPath);
        var infrastructure = typeof(CdnCloudStorage).Assembly;
        logger.LogInformation("Launcher infrastructure identity: {Assembly}, module {ModuleId}",
            infrastructure.FullName, infrastructure.ManifestModule.ModuleVersionId);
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
