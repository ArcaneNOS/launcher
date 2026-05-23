using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Microsoft.Extensions.Logging;

namespace Launcher.Infrastructure.Gameforge;

public sealed class GameforgePipeServerHost : IDisposable
{
    private readonly GameforgeJsonRpcHandler _handler;
    private readonly ILogger<GameforgePipeServerHost> _logger;
    private readonly GameforgeLauncherSettings _settings;
    private readonly object _syncRoot = new();
    private CancellationTokenSource? _cts;
    private bool _disposed;
    private bool _started;
    private Task? _listenerTask;

    public GameforgePipeServerHost(
        GameforgeLauncherSettings settings,
        GameforgeJsonRpcHandler handler,
        ILogger<GameforgePipeServerHost> logger)
    {
        _settings = settings;
        _handler = handler;
        _logger = logger;
    }

    public void EnsureStarted()
    {
        lock (_syncRoot)
        {
            if (_started)
                return;

            _started = true;
            _cts = new CancellationTokenSource();
            _listenerTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _cts?.Cancel();
        try
        {
            _listenerTask?.Wait(_settings.DisposeTimeoutMs);
        }
        catch
        {
            // Listener is best-effort during launcher shutdown.
        }

        _cts?.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var pipe = CreatePipeServer();
            try
            {
                await pipe.WaitForConnectionAsync(cancellationToken);
                _ = Task.Run(() => HandleConnectionAsync(pipe, cancellationToken), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                pipe.Dispose();
                break;
            }
            catch (Exception ex)
            {
                pipe.Dispose();
                _logger.LogWarning(ex, "Gameforge pipe accept failed");
            }
        }
    }

    private NamedPipeServerStream CreatePipeServer()
    {
        return new NamedPipeServerStream(
            _settings.PipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
    }

    private async Task HandleConnectionAsync(
        NamedPipeServerStream pipe,
        CancellationToken cancellationToken)
    {
        await using (pipe)
        {
            var buffer = new byte[4096];
            string? activeSessionId = null;
            var clientProcessId = TryGetClientProcessId(pipe);

            while (!cancellationToken.IsCancellationRequested && pipe.IsConnected)
            {
                int bytesRead;
                try
                {
                    bytesRead = await pipe.ReadAsync(buffer, cancellationToken);
                }
                catch (IOException)
                {
                    break;
                }

                if (bytesRead == 0)
                    break;

                var request = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                GameforgeJsonRpcProcessResult result;
                try
                {
                    result = _handler.Process(request, activeSessionId, clientProcessId);
                }
                catch (JsonException ex)
                {
                    _logger.LogWarning(ex, "Invalid Gameforge JSON-RPC request");
                    continue;
                }

                activeSessionId = result.SessionId;
                if (string.IsNullOrEmpty(result.Response))
                    continue;

                var responseBytes = Encoding.UTF8.GetBytes(result.Response);
                await pipe.WriteAsync(responseBytes, cancellationToken);
                await pipe.FlushAsync(cancellationToken);
            }
        }
    }

    private static int? TryGetClientProcessId(NamedPipeServerStream pipe)
    {
        try
        {
            return GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var processId)
                ? (int)processId
                : null;
        }
        catch
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(
        SafePipeHandle pipe,
        out uint clientProcessId);
}
