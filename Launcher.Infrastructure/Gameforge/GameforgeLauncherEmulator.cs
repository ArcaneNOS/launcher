using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Launcher.Domain;
using Microsoft.Extensions.Logging;

namespace Launcher.Infrastructure.Gameforge;

/// <summary>
///     Emulates the Gameforge launcher to allow NoS0577 authentication.
///     The game client communicates with this emulator via a named pipe using JSON-RPC 2.0.
/// </summary>
public class GameforgeLauncherEmulator : IGameforgeLauncherEmulator
{
    private readonly string _accountName;
    private readonly CancellationTokenSource _cts;
    private readonly int _gameLanguage;
    private readonly string _installPath;
    private readonly ILogger<GameforgeLauncherEmulator> _logger;
    private readonly string _logPath;
    private readonly ManualResetEventSlim _pipeReadyEvent = new(false);
    private readonly GameforgeLauncherSettings _settings;
    private readonly string _token;

    private bool _disposed;
    private Task? _listenerTask;
    private NamedPipeServerStream? _pipeServer;

    public GameforgeLauncherEmulator(
        string accountName,
        string token,
        string installPath,
        int gameLanguage,
        GameforgeLauncherSettings settings,
        ILogger<GameforgeLauncherEmulator> logger)
    {
        _accountName = accountName;
        _token = token;
        _installPath = installPath;
        _gameLanguage = gameLanguage;
        _settings = settings;
        _logger = logger;

        // Setup file logging for debugging
        var appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ArcaneProduct.CompanyFolderName,
            ArcaneProduct.LauncherFolderName);
        Directory.CreateDirectory(appDataPath);
        _logPath = Path.Combine(appDataPath, "gf_emulator.log");
        File.WriteAllText(_logPath, $"=== GF Emulator Started {DateTime.Now} ==={Environment.NewLine}");

        SessionId = Guid.NewGuid().ToString();
        _cts = new CancellationTokenSource();

        Log($"Initializing. Account: {accountName}, SessionId: {SessionId}, Token length: {token?.Length ?? 0}");
        _logger.LogInformation("Gameforge emulator initializing. Account: {Account}, SessionId: {SessionId}",
            accountName, SessionId);

        StartPipeServer();
    }

    public event EventHandler<ClientConnectedEventArgs>? ClientConnected;
    public event EventHandler<JsonRpcRequestEventArgs>? RequestReceived;
    public event EventHandler<EmulatorErrorEventArgs>? ErrorOccurred;

    public string SessionId { get; }
    public bool IsReady => _pipeReadyEvent.IsSet;

    public Task<Process?> LaunchAsync(CancellationToken cancellationToken = default)
    {
        var exePath = Path.Combine(_installPath, _settings.GameExecutable);
        if (!File.Exists(exePath))
            throw new FileNotFoundException("Game executable not found", exePath);

        if (!_pipeReadyEvent.Wait(_settings.PipeReadyTimeoutMs, cancellationToken))
        {
            Log($"WARNING: Pipe not ready within {_settings.PipeReadyTimeoutMs}ms");
            _logger.LogWarning("Pipe not ready within {Timeout}ms", _settings.PipeReadyTimeoutMs);
        }

        if (_settings.KillGameforgeClient)
            KillGameforgeClient();

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = $"gf {_gameLanguage}",
            WorkingDirectory = _installPath,
            UseShellExecute = false
        };
        psi.Environment["_TNT_CLIENT_APPLICATION_ID"] = _settings.ClientApplicationId;
        psi.Environment["_TNT_SESSION_ID"] = SessionId;

        Log($"Launching: {exePath} gf {_gameLanguage}");
        Log($"ENV: _TNT_CLIENT_APPLICATION_ID={_settings.ClientApplicationId}");
        Log($"ENV: _TNT_SESSION_ID={SessionId}");

        _logger.LogInformation("Launching: {ExePath} gf {Language}", exePath, _gameLanguage);
        var process = Process.Start(psi);

        if (process != null)
        {
            Log($"Process started: PID {process.Id}");
            _logger.LogInformation("Process started: PID {ProcessId}", process.Id);
        }
        else
        {
            Log("ERROR: Process.Start returned null");
            _logger.LogWarning("Process.Start returned null");
        }

        return Task.FromResult(process);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Log("Disposing emulator...");
        _logger.LogInformation("Disposing emulator...");

        _cts.Cancel();

        // Disconnect the pipe to unblock WaitForConnectionAsync
        try
        {
            _pipeServer?.Disconnect();
        }
        catch
        {
            // May already be disconnected
        }

        // Wait for listener task
        try
        {
            _listenerTask?.Wait(_settings.DisposeTimeoutMs);
        }
        catch (AggregateException)
        {
            // Task was cancelled
        }

        _pipeServer?.Dispose();
        _cts.Dispose();
        _pipeReadyEvent.Dispose();

        Log("Emulator disposed");
        _logger.LogInformation("Emulator disposed");
        GC.SuppressFinalize(this);
    }

    private void StartPipeServer()
    {
        _listenerTask = Task.Run(() => PipeListenerLoopAsync(_cts.Token));
    }

    private async Task PipeListenerLoopAsync(CancellationToken ct)
    {
        try
        {
            _pipeServer = new NamedPipeServerStream(
                _settings.PipeName,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);

            _pipeReadyEvent.Set();
            Log($"Pipe server created: \\\\.\\pipe\\{_settings.PipeName}");

            while (!ct.IsCancellationRequested)
            {
                Log("Waiting for client connection...");
                _logger.LogDebug("Pipe server ready, waiting for connection...");

                try
                {
                    await _pipeServer.WaitForConnectionAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    Log("Pipe connection wait cancelled");
                    _logger.LogDebug("Pipe connection wait cancelled");
                    break;
                }
                catch (IOException ex) when (ex.Message.Contains("pipe"))
                {
                    Log($"Pipe closed during wait: {ex.Message}");
                    _logger.LogDebug("Pipe closed during wait");
                    break;
                }

                if (ct.IsCancellationRequested) break;

                Log("Client connected to pipe");
                _logger.LogInformation("Client connected to pipe");
                ClientConnected?.Invoke(this, new ClientConnectedEventArgs());

                await HandleConnectionAsync(ct);

                // Must call Disconnect() to reset the pipe for next connection
                // This is required even if the client already disconnected
                try
                {
                    _pipeServer.Disconnect();
                    Log("Pipe disconnected, ready for next connection");
                }
                catch (Exception ex)
                {
                    Log($"Error disconnecting pipe: {ex.Message}, recreating...");
                    // Pipe might be broken, need to recreate
                    _pipeServer.Dispose();
                    _pipeServer = new NamedPipeServerStream(
                        _settings.PipeName,
                        PipeDirection.InOut,
                        NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);
                    Log("Pipe recreated");
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Pipe listener error: {ex}");
            _logger.LogError(ex, "Pipe listener error");
            OnError("Pipe listener error", ex);
        }
        finally
        {
            Log("Pipe listener loop exited");
            _logger.LogDebug("Pipe listener loop exited");
        }
    }

    private async Task HandleConnectionAsync(CancellationToken ct)
    {
        if (_pipeServer == null || !_pipeServer.IsConnected)
            return;

        var buffer = new byte[4096];

        try
        {
            while (!ct.IsCancellationRequested && _pipeServer.IsConnected)
            {
                var bytesRead = await _pipeServer.ReadAsync(buffer, ct);
                if (bytesRead == 0)
                {
                    Log("Client disconnected (0 bytes read)");
                    break;
                }

                var request = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                Log($"Received: {request}");

                var response = ProcessJsonRpcRequest(request);

                if (!string.IsNullOrEmpty(response))
                {
                    Log($"Sending: {response}");
                    var responseBytes = Encoding.UTF8.GetBytes(response);
                    await _pipeServer.WriteAsync(responseBytes, ct);
                    await _pipeServer.FlushAsync(ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            Log("Connection handling cancelled");
        }
        catch (IOException ex)
        {
            Log($"IO error during connection: {ex.Message}");
        }
        catch (Exception ex)
        {
            Log($"Error handling connection: {ex}");
            _logger.LogError(ex, "Error handling connection");
            OnError("Connection error", ex);
        }
    }

    private string ProcessJsonRpcRequest(string request)
    {
        try
        {
            using var doc = JsonDocument.Parse(request);
            var root = doc.RootElement;

            var id = root.GetProperty("id");
            var jsonrpc = root.GetProperty("jsonrpc").GetString() ?? "2.0";
            var method = root.GetProperty("method").GetString() ?? "";

            Log($"Method: {method}");

            var result = method switch
            {
                "ClientLibrary.isClientRunning" => "true",
                "ClientLibrary.initSession" => GetSessionId(root),
                "ClientLibrary.queryAuthorizationCode" => _token,
                "ClientLibrary.queryGameAccountName" => _accountName,
                _ => null
            };

            if (result == null)
            {
                Log($"Unknown method: {method}");
                return "";
            }

            RequestReceived?.Invoke(this, new JsonRpcRequestEventArgs
            {
                Method = method,
                Result = result
            });

            return FormatResponse(id, jsonrpc, result);
        }
        catch (Exception ex)
        {
            Log($"JSON-RPC parse error: {ex.Message}");
            _logger.LogError(ex, "JSON-RPC parse error");
            return "";
        }
    }

    private string GetSessionId(JsonElement root)
    {
        if (root.TryGetProperty("params", out var p) && p.TryGetProperty("sessionId", out var s))
            return s.GetString() ?? SessionId;
        return SessionId;
    }

    private static string FormatResponse(JsonElement id, string jsonrpc, string result)
    {
        var idValue = id.ValueKind == JsonValueKind.Number
            ? id.GetInt32().ToString()
            : $"\"{id.GetString()}\"";

        return $"{{\n    \"id\": {idValue},\n    \"jsonrpc\": \"{jsonrpc}\",\n    \"result\": \"{result}\"\n}}";
    }

    private void KillGameforgeClient()
    {
        try
        {
            foreach (var proc in Process.GetProcessesByName("gfclient"))
            {
                Log($"Killing gfclient.exe: {proc.Id}");
                _logger.LogInformation("Killing gfclient.exe: {ProcessId}", proc.Id);
                proc.Kill();
                proc.WaitForExit(5000);
            }
        }
        catch (Exception ex)
        {
            Log($"Could not kill gfclient: {ex.Message}");
            _logger.LogWarning(ex, "Could not kill gfclient");
        }
    }

    private void Log(string message)
    {
        try
        {
            var line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}";
            File.AppendAllText(_logPath, line);
            Debug.WriteLine($"[GF Emulator] {message}");
        }
        catch
        {
            // Ignore logging errors
        }
    }

    private void OnError(string message, Exception? ex = null)
    {
        ErrorOccurred?.Invoke(this, new EmulatorErrorEventArgs
        {
            Message = message,
            Exception = ex
        });
    }
}
