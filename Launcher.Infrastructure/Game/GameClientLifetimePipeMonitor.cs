using System.IO.Pipes;
using Microsoft.Extensions.Logging;

namespace Launcher.Infrastructure.Game;

public sealed class GameClientLifetimePipeMonitor : IGameClientLifetimeMonitor
{
    public const string EnvironmentVariableName = "ARCANE_CLIENT_LIFETIME_PIPE_NAME";

    private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(20);
    private readonly ILogger<GameClientLifetimePipeMonitor> _logger;

    public GameClientLifetimePipeMonitor(ILogger<GameClientLifetimePipeMonitor> logger)
    {
        _logger = logger;
    }

    public string CreatePipeName(string? accountId)
    {
        var accountPart = string.IsNullOrWhiteSpace(accountId)
            ? "anonymous"
            : Sanitize(accountId);

        return $"ArcaneClientLifetime-{accountPart}-{Guid.NewGuid():N}";
    }

    public IGameClientLifetimeLease Watch(string pipeName, Action<string> onClosed)
    {
        return new GameClientLifetimePipeLease(pipeName, ConnectionTimeout, onClosed, _logger);
    }

    private static string Sanitize(string value)
    {
        Span<char> buffer = stackalloc char[Math.Min(value.Length, 32)];
        var length = 0;
        foreach (var character in value)
        {
            if (length >= buffer.Length)
                break;

            buffer[length++] = char.IsLetterOrDigit(character) ? character : '_';
        }

        return length == 0 ? "account" : new string(buffer[..length]);
    }

    private sealed class GameClientLifetimePipeLease : IGameClientLifetimeLease
    {
        private readonly CancellationTokenSource _cts = new();
        private readonly ILogger _logger;
        private readonly Action<string> _onClosed;
        private readonly NamedPipeServerStream _pipe;
        private readonly Task _watchTask;
        private int _disposed;

        public GameClientLifetimePipeLease(
            string pipeName,
            TimeSpan connectionTimeout,
            Action<string> onClosed,
            ILogger logger)
        {
            PipeName = pipeName;
            _onClosed = onClosed;
            _logger = logger;
            _pipe = new NamedPipeServerStream(
                PipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);
            _watchTask = Task.Run(() => WatchAsync(connectionTimeout));
        }

        public string PipeName { get; }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            _cts.Cancel();
            _pipe.Dispose();
        }

        private async Task WatchAsync(TimeSpan connectionTimeout)
        {
            var reportClosed = true;
            try
            {
                await using var pipe = _pipe;

                using var connectTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                connectTimeoutCts.CancelAfter(connectionTimeout);
                await pipe.WaitForConnectionAsync(connectTimeoutCts.Token);
                _logger.LogInformation("Client lifetime pipe connected: {PipeName}", PipeName);

                var buffer = new byte[1];
                while (!_cts.IsCancellationRequested && pipe.IsConnected)
                {
                    var bytesRead = await pipe.ReadAsync(buffer, _cts.Token);
                    if (bytesRead == 0)
                        break;
                }
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested)
            {
                reportClosed = false;
            }
            catch (ObjectDisposedException) when (_cts.IsCancellationRequested)
            {
                reportClosed = false;
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Client lifetime pipe did not connect before timeout: {PipeName}", PipeName);
            }
            catch (IOException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Client lifetime pipe failed: {PipeName}", PipeName);
            }
            finally
            {
                Interlocked.Exchange(ref _disposed, 1);
                _cts.Dispose();

                if (reportClosed)
                    _onClosed(PipeName);
            }
        }
    }
}
