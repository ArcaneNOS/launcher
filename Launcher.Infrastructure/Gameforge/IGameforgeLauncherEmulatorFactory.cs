namespace Launcher.Infrastructure.Gameforge;

/// <summary>
///     Factory for creating GameforgeLauncherEmulator instances.
/// </summary>
public interface IGameforgeLauncherEmulatorFactory
{
    /// <summary>
    ///     Creates a new Gameforge launcher emulator instance.
    /// </summary>
    /// <param name="accountName">The account name for authentication.</param>
    /// <param name="token">The authentication token.</param>
    /// <param name="installPath">The game installation path.</param>
    /// <param name="gameLanguage">The game language code (default: 0).</param>
    /// <param name="gameExecutable">Optional executable override for local update-disabled mode.</param>
    /// <param name="lifetimePipeName">Optional per-client lifetime pipe name used by the SDK.</param>
    IGameforgeLauncherEmulator Create(
        string accountName,
        string token,
        string installPath,
        int gameLanguage = 0,
        string? gameExecutable = null,
        string? lifetimePipeName = null);
}
