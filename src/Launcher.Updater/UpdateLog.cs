namespace Launcher.Updater;

internal static class UpdateLog
{
    private static string? _logPath;

    public static void Initialize()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Arcane",
            "Launcher",
            "logs");
        Directory.CreateDirectory(directory);
        _logPath = Path.Combine(directory, $"launcher-updater-{DateTime.Now:yyyyMMdd-HHmmss}.log");
    }

    public static void Write(string message)
    {
        try
        {
            File.AppendAllText(_logPath!, $"{DateTimeOffset.UtcNow:O} {message}{Environment.NewLine}");
        }
        catch
        {
        }
    }
}
