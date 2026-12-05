using Launcher.Application.Abstractions;

namespace Launcher.Application.Settings;

public sealed class ConfigureInstallPathUseCase
{
    public const string ConfigureInstallPathArgument = "--configure-install-path";

    private readonly ISettingsRepository _settingsRepository;

    public ConfigureInstallPathUseCase(ISettingsRepository settingsRepository)
    {
        _settingsRepository = settingsRepository;
    }

    public async Task ExecuteAsync(string installPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(installPath))
            throw new ArgumentException("Install path is required.", nameof(installPath));

        var settings = await _settingsRepository.LoadAsync(cancellationToken);
        settings.InstallPath = NormalizeInstallPath(installPath);
        await _settingsRepository.SaveAsync(settings, cancellationToken);
    }

    public static bool TryReadInstallPathArgument(string[] args, out string installPath)
    {
        installPath = string.Empty;

        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            if (string.Equals(arg, ConfigureInstallPathArgument, StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
                    return false;

                installPath = args[index + 1];
                return true;
            }

            var prefix = ConfigureInstallPathArgument + "=";
            if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                installPath = arg[prefix.Length..];
                return !string.IsNullOrWhiteSpace(installPath);
            }
        }

        return false;
    }

    private static string NormalizeInstallPath(string installPath)
    {
        var fullPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(installPath.Trim().Trim('"')));
        var root = Path.GetPathRoot(fullPath);
        if (string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase))
            return fullPath;

        return fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
