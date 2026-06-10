using System.IO;
using Microsoft.Extensions.Logging;

namespace Launcher.App.Core;

/// <summary>
///     Minimal rolling file logger: one file per launcher session under the app-data logs
///     folder, files older than a week cleaned up at startup. Without it, Release builds
///     log nowhere and download problems in the field cannot be diagnosed.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly object _sync = new();
    private readonly string _filePath;
    private StreamWriter? _writer;

    public FileLoggerProvider(string directory)
    {
        Directory.CreateDirectory(directory);
        CleanupOldLogs(directory);
        _filePath = Path.Combine(directory, $"launcher-{DateTime.Now:yyyyMMdd-HHmmss}.log");
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new FileLogger(this, categoryName);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    private void Write(string line)
    {
        lock (_sync)
        {
            _writer ??= new StreamWriter(
                new FileStream(_filePath, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                AutoFlush = true
            };
            _writer.WriteLine(line);
        }
    }

    private static void CleanupOldLogs(string directory)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "launcher-*.log"))
            {
                if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-7))
                    File.Delete(file);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class FileLogger : ILogger
    {
        private readonly FileLoggerProvider _provider;
        private readonly string _category;

        public FileLogger(FileLoggerProvider provider, string category)
        {
            _provider = provider;
            _category = category;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel >= LogLevel.Information;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{logLevel}] {_category}: {formatter(state, exception)}";
            if (exception is not null)
                line += Environment.NewLine + exception;

            try
            {
                _provider.Write(line);
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }
}
